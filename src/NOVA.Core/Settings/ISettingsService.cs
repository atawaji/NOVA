using NOVA.Contracts.Settings;

namespace NOVA.Core.Settings;

/// <summary>
/// Application settings contract. All reads and writes go through the validated,
/// layered settings service; callers never read or write JSON files directly.
/// </summary>
public interface ISettingsService
{
    /// <summary>Currently active, validated settings.</summary>
    NovaSettings Current { get; }

    /// <summary>Absolute path of the primary settings file.</summary>
    string SettingsFilePath { get; }

    /// <summary>Absolute path of the last-known-good backup file.</summary>
    string LastKnownGoodFilePath { get; }

    /// <summary>Raised after settings are successfully saved and become active.</summary>
    event EventHandler<SettingsChangedEventArgs>? Changed;

    /// <summary>
    /// Loads the primary settings file, falling back to the last-known-good backup
    /// and finally built-in defaults. Never throws for malformed user content.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded document and how it was obtained.</returns>
    Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and atomically saves settings. Invalid documents are rejected
    /// and the previously active settings remain unchanged.
    /// </summary>
    /// <param name="settings">Settings document to validate and save.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The save outcome and active settings.</returns>
    Task<SettingsSaveResult> SaveAsync(NovaSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// Serializes a read-modify-write update so concurrent callers cannot lose
    /// each other's changes or corrupt the file.
    /// </summary>
    /// <param name="update">Function producing the next settings document.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The save outcome and active settings.</returns>
    Task<SettingsSaveResult> UpdateAsync(
        Func<NovaSettings, NovaSettings> update,
        CancellationToken cancellationToken = default);

    /// <summary>Restores built-in defaults and persists them.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The save outcome and active settings.</returns>
    Task<SettingsSaveResult> ResetAsync(CancellationToken cancellationToken = default);
}
