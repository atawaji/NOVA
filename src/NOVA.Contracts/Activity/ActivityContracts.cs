namespace NOVA.Contracts.Activity;

/// <summary>Outcome state of a user-visible action or lifecycle event.</summary>
public enum ActivityStatus
{
    /// <summary>The action or event was informational.</summary>
    Info,

    /// <summary>The action started and has not finished.</summary>
    Started,

    /// <summary>The action completed successfully.</summary>
    Succeeded,

    /// <summary>The action failed.</summary>
    Failed,

    /// <summary>The action was cancelled.</summary>
    Cancelled,

    /// <summary>The action was denied by policy or validation.</summary>
    Denied
}

/// <summary>Importance of an activity record for diagnostics.</summary>
public enum ActivitySeverity
{
    /// <summary>Verbose development detail.</summary>
    Debug,

    /// <summary>Normal operational information.</summary>
    Information,

    /// <summary>Recoverable problem or warning.</summary>
    Warning,

    /// <summary>Error or failed operation.</summary>
    Error
}

/// <summary>
/// One privacy-minimized activity/audit record. It never contains raw conversation
/// text, full file contents, credentials or arbitrary parameter payloads.
/// </summary>
/// <param name="EventId">Unique event identifier.</param>
/// <param name="CorrelationId">Identifier linking related events.</param>
/// <param name="TimestampUtc">Event time in UTC.</param>
/// <param name="Category">Stable category such as <c>shell</c>, <c>settings</c> or <c>activity</c>.</param>
/// <param name="Action">Stable action name such as <c>shell.navigation</c>.</param>
/// <param name="Status">Outcome state.</param>
/// <param name="Severity">Diagnostic importance.</param>
/// <param name="Actor">Actor summary, normally <c>user</c> or <c>system</c>.</param>
/// <param name="CapabilityId">Capability identifier when the event belongs to a capability.</param>
/// <param name="TargetSummary">Short, redacted target summary; never raw content.</param>
/// <param name="DurationMs">Optional duration in milliseconds.</param>
/// <param name="Metadata">Optional redacted key/value metadata.</param>
public sealed record ActivityEvent(
    string EventId,
    string CorrelationId,
    DateTimeOffset TimestampUtc,
    string Category,
    string Action,
    ActivityStatus Status,
    ActivitySeverity Severity,
    string? Actor,
    string? CapabilityId,
    string? TargetSummary,
    long? DurationMs,
    IReadOnlyDictionary<string, string>? Metadata);

/// <summary>Input used to record an activity event.</summary>
/// <param name="Category">Stable category.</param>
/// <param name="Action">Stable action name.</param>
/// <param name="Status">Outcome state.</param>
/// <param name="Severity">Diagnostic importance.</param>
/// <param name="Actor">Optional actor summary.</param>
/// <param name="CapabilityId">Optional capability identifier.</param>
/// <param name="TargetSummary">Optional short target summary; redacted before storage.</param>
/// <param name="DurationMs">Optional duration in milliseconds.</param>
/// <param name="Metadata">Optional metadata; secret-looking keys and values are redacted.</param>
/// <param name="CorrelationId">Optional correlation identifier; generated when absent.</param>
public sealed record ActivityEventDraft(
    string Category,
    string Action,
    ActivityStatus Status,
    ActivitySeverity Severity = ActivitySeverity.Information,
    string? Actor = "system",
    string? CapabilityId = null,
    string? TargetSummary = null,
    long? DurationMs = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? CorrelationId = null);

/// <summary>Query for activity records, newest first.</summary>
/// <param name="MaxItems">Maximum records to return (1-1000).</param>
/// <param name="Status">Optional status filter.</param>
/// <param name="Category">Optional category filter.</param>
/// <param name="SinceUtc">Optional lower timestamp bound.</param>
public sealed record ActivityQuery(
    int MaxItems = 100,
    ActivityStatus? Status = null,
    string? Category = null,
    DateTimeOffset? SinceUtc = null);

/// <summary>One page of activity records.</summary>
/// <param name="Items">Newest-first records.</param>
/// <param name="TotalCount">Total records currently retained.</param>
/// <param name="SkippedCorruptEntries">Corrupt stored lines skipped while loading.</param>
/// <param name="IsTruncated">True when more records matched than were returned.</param>
public sealed record ActivityPage(
    IReadOnlyList<ActivityEvent> Items,
    int TotalCount,
    int SkippedCorruptEntries,
    bool IsTruncated);

/// <summary>Redacted preview of a diagnostic export.</summary>
/// <param name="EventCount">Number of retained events that would be exported.</param>
/// <param name="OldestUtc">Oldest retained event time, if any.</param>
/// <param name="NewestUtc">Newest retained event time, if any.</param>
/// <param name="Sample">Small redacted sample for display.</param>
/// <param name="RedactionNotice">Explanation of what is excluded from the export.</param>
public sealed record DiagnosticExportPreview(
    int EventCount,
    DateTimeOffset? OldestUtc,
    DateTimeOffset? NewestUtc,
    IReadOnlyList<ActivityEvent> Sample,
    string RedactionNotice);

/// <summary>Result of writing a diagnostic export.</summary>
/// <param name="Success">True when the export was written.</param>
/// <param name="Path">Destination path when successful.</param>
/// <param name="EventCount">Number of events written.</param>
/// <param name="Message">Failure or status message.</param>
public sealed record DiagnosticExportResult(bool Success, string? Path, int EventCount, string? Message);

/// <summary>Result of recording an activity event.</summary>
/// <param name="Success">True when the event was stored.</param>
/// <param name="Event">Stored event when successful.</param>
/// <param name="Message">Failure message when not successful.</param>
public sealed record ActivityRecordResult(bool Success, ActivityEvent? Event, string? Message);
