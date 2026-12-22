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
public sealed record LanguageInteractionResult(
    bool Success,
    LanguageInteractionStatus Status,
    InterpretationEnvelope? Envelope,
    string? Message,
    long DurationMs,
    bool SessionReset);
