namespace NOVA.Contracts.Language;

/// <summary>Outcome of an application-level interpretation request.</summary>
public enum LanguageInteractionStatus
{
    /// <summary>The language engine produced a structured interpretation.</summary>
    Succeeded,

    /// <summary>The request was rejected before interpretation (for example, input too long).</summary>
    InvalidInput,

    /// <summary>The interpretation exceeded the configured timeout and the session was recycled.</summary>
    TimedOut,

    /// <summary>The caller cancelled the request and any affected session was recycled.</summary>
    Cancelled,

    /// <summary>The language engine failed unexpectedly and the session was recycled.</summary>
    Failed
}

/// <summary>Outcome of an explicit conversation session control request.</summary>
public enum LanguageSessionActionStatus
{
    /// <summary>An active pending clarification was abandoned; the session remains usable.</summary>
    Abandoned,

    /// <summary>There was no active pending clarification to abandon.</summary>
    NothingPending,

    /// <summary>The request was cancelled before any session state changed.</summary>
    Cancelled,

    /// <summary>The control request failed; the conversation session may have been reset.</summary>
    Failed
}

/// <summary>
/// Result of interpreting one utterance through the application language service.
/// A successful result always carries a typed <see cref="InterpretationEnvelope"/>
/// that describes intent only and carries no execution authority.
/// </summary>
/// <param name="Success">True only when <see cref="Status"/> is <see cref="LanguageInteractionStatus.Succeeded"/>.</param>
/// <param name="Status">Stable outcome of the request.</param>
/// <param name="Envelope">Typed interpretation when successful; otherwise <see langword="null"/>.</param>
/// <param name="Message">Safe user-facing explanation when unsuccessful; never contains raw input.</param>
/// <param name="DurationMs">Elapsed wall-clock duration of the request.</param>
/// <param name="SessionReset">True when the previous conversation session was discarded and the next request starts a new session.</param>
/// <param name="SessionExpired">
/// True when the previous conversation context expired after inactivity and this request
/// started a fresh session before interpreting.
/// </param>
/// <param name="IsCorrection">
/// True when the request was an explicit user correction that discarded the previous
/// pending clarification/context before interpreting the corrected text.
/// </param>
public sealed record LanguageInteractionResult(
    bool Success,
    LanguageInteractionStatus Status,
    InterpretationEnvelope? Envelope,
    string? Message,
    long DurationMs,
    bool SessionReset,
    bool SessionExpired = false,
    bool IsCorrection = false);

/// <summary>
/// Result of an explicit conversation session control request such as abandoning a
/// pending clarification. A successful result never executes an operation.
/// </summary>
/// <param name="Success">
/// True when <see cref="Status"/> is <see cref="LanguageSessionActionStatus.Abandoned"/>
/// or <see cref="LanguageSessionActionStatus.NothingPending"/>.
/// </param>
/// <param name="Status">Stable outcome of the control request.</param>
/// <param name="Message">Safe user-facing explanation; never contains raw input.</param>
/// <param name="SessionReset">True when the conversation session was discarded after a failure.</param>
/// <param name="SessionExpired">True when the previous conversation context had expired after inactivity.</param>
public sealed record LanguageSessionActionResult(
    bool Success,
    LanguageSessionActionStatus Status,
    string? Message,
    bool SessionReset = false,
    bool SessionExpired = false);
