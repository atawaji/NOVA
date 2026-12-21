using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NOVA.Contracts.Settings;

namespace NOVA.Core.Settings;

/// <summary>
/// Validated, atomic JSON-backed settings service with last-known-good recovery.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private const string SettingsFileName = "settings.json";
    private const string LastGoodFileName = "settings.last-good.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _stateGate = new();
    private NovaSettings _current = NovaSettings.CreateDefault();

    /// <summary>Creates a settings service rooted at a directory.</summary>
    /// <param name="settingsDirectory">
    /// Directory containing settings.json and settings.last-good.json. Created on first save.
    /// </param>
    public SettingsService(string settingsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);

        var fullDirectory = Path.GetFullPath(settingsDirectory);
        SettingsFilePath = Path.Combine(fullDirectory, SettingsFileName);
        LastKnownGoodFilePath = Path.Combine(fullDirectory, LastGoodFileName);
    }

    /// <inheritdoc />
    public NovaSettings Current
    {
        get
        {
            lock (_stateGate)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc />
    public string SettingsFilePath { get; }

    /// <inheritdoc />
    public string LastKnownGoodFilePath { get; }

    /// <inheritdoc />
    public event EventHandler<SettingsChangedEventArgs>? Changed;

    /// <inheritdoc />
    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await LoadCoreAsync(cancellationToken).ConfigureAwait(false);
            lock (_stateGate)
            {
                _current = result.Settings;
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<SettingsSaveResult> SaveAsync(
        NovaSettings settings,
        CancellationToken cancellationToken = default)
    {
        NovaSettings? activated = null;
        SettingsSaveResult result;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            result = await SaveCoreAsync(settings, cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                lock (_stateGate)
                {
                    _current = result.Settings;
                }

                activated = result.Settings;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (activated is not null)
        {
            Changed?.Invoke(this, new SettingsChangedEventArgs(activated));
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<SettingsSaveResult> UpdateAsync(
        Func<NovaSettings, NovaSettings> update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        NovaSettings? activated = null;
        SettingsSaveResult result;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            NovaSettings next;
            try
            {
                next = update(Current);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = new SettingsSaveResult(
                    false,
                    [new SettingsValidationError("settings", $"Update failed: {ex.Message}")],
                    Current);
                return result;
            }

            result = await SaveCoreAsync(next, cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                lock (_stateGate)
                {
                    _current = result.Settings;
                }

                activated = result.Settings;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (activated is not null)
        {
            Changed?.Invoke(this, new SettingsChangedEventArgs(activated));
        }

        return result;
    }

    /// <inheritdoc />
    public Task<SettingsSaveResult> ResetAsync(CancellationToken cancellationToken = default) =>
        SaveAsync(NovaSettings.CreateDefault(), cancellationToken);

    private async Task<SettingsLoadResult> LoadCoreAsync(CancellationToken cancellationToken)
    {
        var primaryExists = File.Exists(SettingsFilePath);
        if (primaryExists)
        {
            var primary = await TryReadValidAsync(SettingsFilePath, cancellationToken).ConfigureAwait(false);
            if (primary.Settings is not null)
            {
                return new SettingsLoadResult(primary.Settings, SettingsLoadStatus.Loaded, null);
            }
        }

        if (File.Exists(LastKnownGoodFilePath))
        {
            var backup = await TryReadValidAsync(LastKnownGoodFilePath, cancellationToken).ConfigureAwait(false);
            if (backup.Settings is not null)
            {
                var reason = primaryExists
                    ? "The primary settings file was invalid; restored the last-known-good settings."
                    : "The primary settings file was missing; restored the last-known-good settings.";
                return new SettingsLoadResult(
                    backup.Settings,
                    SettingsLoadStatus.RecoveredFromLastGood,
                    reason);
            }
        }

        if (primaryExists)
        {
            return new SettingsLoadResult(
                NovaSettings.CreateDefault(),
                SettingsLoadStatus.RejectedPrimary,
                "The settings files were invalid; built-in defaults are active.");
        }

        return new SettingsLoadResult(NovaSettings.CreateDefault(), SettingsLoadStatus.Defaults, null);
    }

    private static async Task<(NovaSettings? Settings, string? Error)> TryReadValidAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize<NovaSettings>(json, SerializerOptions);
            var validation = SettingsValidator.Validate(parsed);
            if (!validation.IsValid || parsed is null)
            {
                return (null, "Settings validation failed.");
            }

            return (parsed.Normalize(), null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return (null, "Settings file could not be read.");
        }
    }

    private async Task<SettingsSaveResult> SaveCoreAsync(
        NovaSettings settings,
        CancellationToken cancellationToken)
    {
        var validation = SettingsValidator.Validate(settings);
        if (!validation.IsValid || settings is null)
        {
            return new SettingsSaveResult(false, validation.Errors, Current);
        }

        var normalized = settings.Normalize();
        var directory = Path.GetDirectoryName(SettingsFilePath)!;
        var tempPath = Path.Combine(directory, $".settings.{Guid.NewGuid():N}.tmp");
        var backupTempPath = Path.Combine(directory, $".settings-backup.{Guid.NewGuid():N}.tmp");

        try
        {
            Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(normalized, SerializerOptions);
            await File.WriteAllTextAsync(tempPath, json, Utf8NoBom, cancellationToken).ConfigureAwait(false);

            if (File.Exists(SettingsFilePath))
            {
                var existing = await TryReadValidAsync(SettingsFilePath, cancellationToken).ConfigureAwait(false);
                if (existing.Settings is not null)
                {
                    File.Copy(SettingsFilePath, backupTempPath, overwrite: true);
                    File.Move(backupTempPath, LastKnownGoodFilePath, overwrite: true);
                }
            }

            File.Move(tempPath, SettingsFilePath, overwrite: true);
            return new SettingsSaveResult(true, [], normalized);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new SettingsSaveResult(
                false,
                [new SettingsValidationError("settings", $"Unable to save settings: {ex.Message}")],
                Current);
        }
        finally
        {
            TryDelete(tempPath);
            TryDelete(backupTempPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of temporary files only.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temporary files only.
        }
    }
}
