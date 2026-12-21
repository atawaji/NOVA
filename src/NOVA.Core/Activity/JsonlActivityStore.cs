using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NOVA.Contracts.Activity;

namespace NOVA.Core.Activity;

/// <summary>
/// Append-only JSON Lines activity store with redaction-aware retention,
/// corruption tolerance and serialized concurrent writes.
/// </summary>
internal sealed class JsonlActivityStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _logPath;

    public JsonlActivityStore(string logPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logPath);
        _logPath = Path.GetFullPath(logPath);
    }

    public string LogPath => _logPath;

    public async Task AppendAndPruneAsync(
        ActivityEvent activityEvent,
        int retentionDays,
        int maxEntries,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_logPath)!;
            Directory.CreateDirectory(directory);

            var line = JsonSerializer.Serialize(activityEvent, SerializerOptions) + "\n";
            var bytes = Utf8NoBom.GetBytes(line);
            await using (var stream = new FileStream(
                             _logPath,
                             FileMode.Append,
                             FileAccess.Write,
                             FileShare.Read,
                             4096,
                             FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var (valid, skipped) = await ReadAllCoreAsync(cancellationToken).ConfigureAwait(false);
            var cutoff = nowUtc - TimeSpan.FromDays(Math.Max(1, retentionDays));
            var kept = valid
                .Where(item => item.TimestampUtc >= cutoff)
                .OrderByDescending(item => item.TimestampUtc)
                .Take(Math.Max(1, maxEntries))
                .OrderBy(item => item.TimestampUtc)
                .ToArray();

            if (skipped > 0 || kept.Length != valid.Count)
            {
                await RewriteCoreAsync(kept, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(IReadOnlyList<ActivityEvent> Events, int SkippedCorruptEntries)> ReadAllAsync(
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadAllCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(int ExportedCount, int SkippedCorruptEntries)> ExportAsync(
        string destinationPath,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (events, skipped) = await ReadAllCoreAsync(cancellationToken).ConfigureAwait(false);
            var fullDestination = Path.GetFullPath(destinationPath);
            if (string.Equals(fullDestination, _logPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Diagnostic export cannot overwrite the active activity log.");
            }

            var directory = Path.GetDirectoryName(fullDestination)!;
            Directory.CreateDirectory(directory);
            var tempPath = Path.Combine(directory, $".activity-export.{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var stream = new FileStream(
                                 tempPath,
                                 FileMode.CreateNew,
                                 FileAccess.Write,
                                 FileShare.None,
                                 4096,
                                 FileOptions.Asynchronous))
                {
                    foreach (var item in events.OrderBy(item => item.TimestampUtc))
                    {
                        var bytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(item, SerializerOptions) + "\n");
                        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    }

                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(tempPath, fullDestination, overwrite: true);
                return (events.Count, skipped);
            }
            finally
            {
                TryDelete(tempPath);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(List<ActivityEvent> Events, int Skipped)> ReadAllCoreAsync(
        CancellationToken cancellationToken)
    {
        var events = new List<ActivityEvent>();
        var skipped = 0;
        if (!File.Exists(_logPath))
        {
            return (events, skipped);
        }

        try
        {
            await using var stream = new FileStream(
                _logPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: true);
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var item = JsonSerializer.Deserialize<ActivityEvent>(line, SerializerOptions);
                    if (IsValidStoredEvent(item))
                    {
                        events.Add(item!);
                    }
                    else
                    {
                        skipped++;
                    }
                }
                catch (JsonException)
                {
                    skipped++;
                }
            }
        }
        catch (IOException)
        {
            // A transient read failure is treated as an empty snapshot; the next
            // successful write or query will read the file again.
        }

        return (events, skipped);
    }

    private async Task RewriteCoreAsync(
        IReadOnlyList<ActivityEvent> events,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_logPath)!;
        var tempPath = Path.Combine(directory, $".activity.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             4096,
                             FileOptions.Asynchronous))
            {
                foreach (var item in events)
                {
                    var bytes = Utf8NoBom.GetBytes(JsonSerializer.Serialize(item, SerializerOptions) + "\n");
                    await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                }

                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, _logPath, overwrite: true);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static bool IsValidStoredEvent(ActivityEvent? item) =>
        item is not null
        && !string.IsNullOrWhiteSpace(item.EventId)
        && !string.IsNullOrWhiteSpace(item.Category)
        && !string.IsNullOrWhiteSpace(item.Action);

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
