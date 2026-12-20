namespace NOVA.Contracts.Language;

/// <summary>
/// NOVA's language service boundary. Converts user utterances into typed
/// <see cref="InterpretationEnvelope"/> results and owns conversation session
/// lifecycle. Implementations must be deterministic, must not execute OS actions,
/// and must keep all conversation state inside <see cref="ILanguageSession"/>.
/// </summary>
public interface ILanguageService
{
    /// <summary>Creates a new, isolated conversation session.</summary>
    /// <returns>The session handle. It belongs to this service instance only.</returns>
    ILanguageSession CreateSession();

    /// <summary>
    /// Interprets one utterance in the given session. Empty or whitespace input is
    /// interpreted as <see cref="LanguageOutcome.Unknown"/>; never throws for
    /// malformed text.
    /// </summary>
    /// <param name="session">Session created by this service instance.</param>
    /// <param name="input">Raw user input. Treated as untrusted data, never as a command string.</param>
    /// <param name="cancellationToken">Cancels interpretation before it reasons about the input.</param>
    /// <returns>The typed interpretation envelope.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="session"/> is null.</exception>
    /// <exception cref="ForeignLanguageSessionException">
    /// <paramref name="session"/> was not created by this service instance or was closed.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    InterpretationEnvelope Interpret(ILanguageSession session, string input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads declarative intent and vocabulary configuration from JSON. Loading is
    /// all-or-nothing: a document with any error registers nothing.
    /// </summary>
    /// <param name="json">Configuration document.</param>
    /// <returns>Success flag and diagnostics.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    IntentConfigurationResult LoadIntentConfiguration(string json);

    /// <summary>
    /// Loads declarative intent and vocabulary configuration from a file. A missing
    /// file is reported as a failed result, not an exception.
    /// </summary>
    /// <param name="filePath">Path to the configuration document.</param>
    /// <returns>Success flag and diagnostics.</returns>
    /// <exception cref="ArgumentException"><paramref name="filePath"/> is null or whitespace.</exception>
    IntentConfigurationResult LoadIntentConfigurationFile(string filePath);

    /// <summary>Closes a session created by this service and releases its conversation state.</summary>
    /// <param name="session">Session created by this service instance.</param>
    /// <exception cref="ForeignLanguageSessionException">
    /// <paramref name="session"/> was not created by this service instance or was already closed.
    /// </exception>
    void CloseSession(ILanguageSession session);
}

/// <summary>
/// One isolated conversation. Holds all pending questions, collected slots and
/// history for that conversation; never shared between conversations or services.
/// </summary>
public interface ILanguageSession
{
    /// <summary>NOVA-owned session identifier.</summary>
    string Id { get; }

    /// <summary>True while the session is waiting for the user to answer a prompt.</summary>
    bool HasPendingQuestion { get; }

    /// <summary>Clears history, slots and any pending question, leaving the session usable.</summary>
    void Reset();

    /// <summary>Cancels any pending question and clears the conversation state.</summary>
    void Cancel();
}

/// <summary>One diagnostic emitted while loading intent configuration.</summary>
/// <param name="Severity">Whether the issue is a warning or an error.</param>
/// <param name="Location">Document location (for example an intent id) the issue refers to.</param>
/// <param name="Message">Human-readable description.</param>
public sealed record IntentConfigurationIssue(
    ConfigurationIssueSeverity Severity,
    string Location,
    string Message);

/// <summary>Result of loading declarative intent configuration.</summary>
/// <param name="Success">True when no error-severity issue was reported and the document was registered.</param>
/// <param name="Issues">Warnings and errors reported for the document.</param>
public sealed record IntentConfigurationResult(
    bool Success,
    IReadOnlyList<IntentConfigurationIssue> Issues)
{
    /// <summary>Issues with <see cref="ConfigurationIssueSeverity.Error"/> severity.</summary>
    public IEnumerable<IntentConfigurationIssue> Errors =>
        Issues.Where(i => i.Severity == ConfigurationIssueSeverity.Error);
}

/// <summary>
/// Thrown when a session is used with a language service that does not own it, or
/// after the session was closed. Sessions are never shared between service instances.
/// </summary>
public sealed class ForeignLanguageSessionException : InvalidOperationException
{
    /// <summary>Creates the exception for the given session identifier.</summary>
    /// <param name="sessionId">Identifier of the rejected session.</param>
    /// <param name="message">Description of the rejection.</param>
    public ForeignLanguageSessionException(string sessionId, string message)
        : base(message)
    {
        SessionId = sessionId;
    }

    /// <summary>Identifier of the rejected session.</summary>
    public string SessionId { get; }
}
