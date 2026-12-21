using NOVA.Contracts.Activity;
using NOVA.Core.Settings;

namespace NOVA.Core.Activity;

/// <summary>
/// Default activity service: redacts, appends, enforces retention and exposes
/// privacy-aware query and export operations.
/// </summary>
public sealed class ActivityService : IActivityService
{
    /// <summary>Explanation shown with diagnostic export previews.</summary>
    public const string ExportRedactionNotice =
        "Exports contain redacted activity metadata only: no conversation content, file contents, credentials, tokens or raw command payloads.";

    private readonly JsonlActivityStore _store;
    private readonly ISettingsService _settings;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates an activity service.</summary>
    /// <param name="logFilePath">JSON Lines log file path.</param>
    /// <param name="settings">Settings service supplying retention and privacy policy.</param>
    /// <param name="timeProvider">Optional clock for deterministic testing.</param>
    public ActivityService(
        string logFilePath,
        ISettingsService settings,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFilePath);
        ArgumentNullException.ThrowIfNull(settings);

        _store = new JsonlActivityStore(logFilePath);
        _settings = settings;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string LogFilePath => _store.LogPath;

    /// <inheritdoc />
    public async Task<ActivityRecordResult> RecordAsync(
        ActivityEventDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (draft is null)
        {
            return new ActivityRecordResult(false, null, "An activity event draft is required.");
        }

        if (string.IsNullOrWhiteSpace(draft.Category) || draft.Category.Trim().Length > 100)
        {
            return new ActivityRecordResult(false, null, "Activity category must be 1-100 characters.");
        }

        if (string.IsNullOrWhiteSpace(draft.Action) || draft.Action.Trim().Length > 100)
        {
            return new ActivityRecordResult(false, null, "Activity action must be 1-100 characters.");
        }

        var now = _timeProvider.GetUtcNow();
        var correlationId = string.IsNullOrWhiteSpace(draft.CorrelationId)
            ? Guid.NewGuid().ToString("N")
            : ActivityRedactor.RedactText(draft.CorrelationId.Trim(), 128)!;
        var activityEvent = ActivityRedactor.CreateEvent(
            draft,
            now,
            Guid.NewGuid().ToString("N"),
            correlationId);

        var privacy = _settings.Current.PrivacySettings;
        if (!privacy.IncludeTargetSummaries)
        {
            activityEvent = activityEvent with { TargetSummary = null };
        }

        try
        {
            await _store.AppendAndPruneAsync(
                activityEvent,
                privacy.ActivityRetentionDays,
                privacy.MaxActivityEntries,
                now,
                cancellationToken).ConfigureAwait(false);
            return new ActivityRecordResult(true, activityEvent, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new ActivityRecordResult(false, null, $"Unable to record activity: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task<ActivityPage> QueryAsync(
        ActivityQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var (events, skipped) = await _store.ReadAllAsync(cancellationToken).ConfigureAwait(false);
        var filtered = events
            .Where(item => query.Status is null || item.Status == query.Status)
            .Where(item => string.IsNullOrWhiteSpace(query.Category)
                || string.Equals(item.Category, query.Category.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(item => query.SinceUtc is null || item.TimestampUtc >= query.SinceUtc)
            .OrderByDescending(item => item.TimestampUtc)
            .ToArray();

        var maxItems = Math.Clamp(query.MaxItems, 1, 1000);
        var page = filtered.Take(maxItems).ToArray();
        return new ActivityPage(page, events.Count, skipped, filtered.Length > page.Length);
    }

    /// <inheritdoc />
    public async Task<DiagnosticExportPreview> GetExportPreviewAsync(
        CancellationToken cancellationToken = default)
    {
        var (events, _) = await _store.ReadAllAsync(cancellationToken).ConfigureAwait(false);
        var ordered = events.OrderByDescending(item => item.TimestampUtc).ToArray();
        return new DiagnosticExportPreview(
            ordered.Length,
            ordered.Length == 0 ? null : ordered.Min(item => item.TimestampUtc),
            ordered.Length == 0 ? null : ordered.Max(item => item.TimestampUtc),
            ordered.Take(5).ToArray(),
            ExportRedactionNotice);
    }

    /// <inheritdoc />
    public async Task<DiagnosticExportResult> ExportAsync(
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return new DiagnosticExportResult(false, null, 0, "A destination path is required.");
        }

        try
        {
            var fullPath = Path.GetFullPath(destinationPath);
            var (count, skipped) = await _store.ExportAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var message = skipped > 0
                ? $"Exported {count} events; skipped {skipped} corrupt stored entries."
                : $"Exported {count} events.";
            return new DiagnosticExportResult(true, fullPath, count, message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return new DiagnosticExportResult(false, null, 0, $"Unable to export diagnostics: {ex.Message}");
        }
    }
}
