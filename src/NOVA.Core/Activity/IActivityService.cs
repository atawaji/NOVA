using NOVA.Contracts.Activity;

namespace NOVA.Core.Activity;

/// <summary>
/// Activity, audit and diagnostic-export contract used by application services
/// and the shell. Implementations must never persist unredacted secrets.
/// </summary>
public interface IActivityService
{
    /// <summary>Absolute path of the active JSON Lines activity log.</summary>
    string LogFilePath { get; }

    /// <summary>Records one redacted activity event and applies retention policy.</summary>
    /// <param name="draft">Event input.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The record outcome.</returns>
    Task<ActivityRecordResult> RecordAsync(
        ActivityEventDraft draft,
        CancellationToken cancellationToken = default);

    /// <summary>Queries retained activity events, newest first.</summary>
    /// <param name="query">Filter and page size.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching events and corruption metadata.</returns>
    Task<ActivityPage> QueryAsync(
        ActivityQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>Builds a redacted preview of what a diagnostic export would contain.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Export preview.</returns>
    Task<DiagnosticExportPreview> GetExportPreviewAsync(CancellationToken cancellationToken = default);

    /// <summary>Writes a redacted JSON Lines diagnostic export.</summary>
    /// <param name="destinationPath">Destination file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Export outcome.</returns>
    Task<DiagnosticExportResult> ExportAsync(
        string destinationPath,
        CancellationToken cancellationToken = default);
}
