using NOVA.Contracts.Language;

namespace NOVA.Contracts.Conversation;

/// <summary>
/// Kind of entry shown in the Assistant conversation history. User text, assistant
/// text replies and proposed operations are distinct so a host can always tell a
/// reply apart from a declarative proposal that has not been executed.
/// </summary>
public enum ConversationEntryKind
{
    /// <summary>Text entered by the user for one conversation turn or correction.</summary>
    UserMessage,

    /// <summary>Plain assistant text reply. It never carries a proposed operation.</summary>
    AssistantReply,

    /// <summary>
    /// Structured declarative operation proposal. It is not approved, not validated
    /// against the capability registry and never executed by the conversation layer.
    /// </summary>
    ProposedOperation,

    /// <summary>Neutral session notice (for example context expiry or abandoned clarification).</summary>
    Notice
}

/// <summary>Progress stages reported while one conversation turn is processed.</summary>
public enum ConversationProgressStage
{
    /// <summary>The turn has been accepted and is waiting to be interpreted.</summary>
    Preparing,

    /// <summary>The deterministic language service is interpreting the utterance.</summary>
    Interpreting,

    /// <summary>The turn finished (successfully or not) and no further progress is expected.</summary>
    Completed
}

/// <summary>
/// One step inside a <see cref="ConversationActionCard"/>. Permission, risk and
/// outcome text are claims from language configuration and must not be trusted
/// until NOVA's capability registry and authorization policy re-derive them.
/// </summary>
/// <param name="CapabilityId">Proposed capability identifier; not validated by the conversation layer.</param>
/// <param name="Parameters">Typed named parameter values resolved from conversation slots.</param>
/// <param name="Dependencies">Capability identifiers the proposed step depends on.</param>
/// <param name="ClaimedPermission">Permission claimed by the language configuration, if any.</param>
/// <param name="ClaimedRisk">Risk label claimed by the language configuration, if any.</param>
/// <param name="Precondition">Precondition text claimed by the language configuration, if any.</param>
/// <param name="ExpectedOutcome">Expected outcome text claimed by the language configuration, if any.</param>
public sealed record ConversationActionStep(
    string CapabilityId,
    IReadOnlyDictionary<string, string?> Parameters,
    IReadOnlyList<string> Dependencies,
    string? ClaimedPermission,
    string? ClaimedRisk,
    string? Precondition,
    string? ExpectedOutcome);

/// <summary>
/// Structured declarative action card shown for a proposed operation. The card is
/// display-only: it is explicitly not executed and carries no approval.
/// </summary>
/// <param name="ProposalId">Identifier of the language-layer proposal.</param>
/// <param name="IntentId">Resolved intent identifier, when available.</param>
/// <param name="IntentName">Human-readable intent name, when available.</param>
/// <param name="Status">Maturity reported by the language layer.</param>
/// <param name="Steps">Ordered proposed capability steps.</param>
/// <param name="Confidence">Confidence score of the resolved intent.</param>
/// <param name="MissingInformation">Required information reported as unavailable.</param>
/// <param name="Warnings">Non-fatal warnings reported with the proposal.</param>
public sealed record ConversationActionCard(
    string ProposalId,
    string? IntentId,
    string? IntentName,
    PlanProposalStatus Status,
    IReadOnlyList<ConversationActionStep> Steps,
    double Confidence,
    IReadOnlyList<string> MissingInformation,
    IReadOnlyList<string> Warnings);

/// <summary>
/// One entry in the in-memory conversation history for the active session.
/// User and assistant entries carry text; proposed operations carry an action card;
/// notices are neutral session status text. Entries are never written to durable
/// storage by F02 and are discarded on session reset or context expiry.
/// </summary>
/// <param name="EntryId">Stable identifier for this history entry.</param>
/// <param name="SessionId">Conversation session that owns the entry.</param>
/// <param name="CorrelationId">Correlation identifier of the turn, when the entry came from interpretation.</param>
/// <param name="Sequence">Monotonic sequence number within the retained history.</param>
/// <param name="TimestampUtc">UTC time the entry was appended.</param>
/// <param name="Kind">Entry kind distinguishing replies from proposed operations.</param>
/// <param name="Text">Text for user messages, assistant replies and notices; null for action cards.</param>
/// <param name="ActionCard">Structured proposal for <see cref="ConversationEntryKind.ProposedOperation"/>; otherwise null.</param>
/// <param name="IsCorrection">True when the user message was submitted as an explicit correction.</param>
/// <param name="Outcome">Interpretation outcome for assistant entries, when applicable.</param>
/// <param name="Move">Dialogue move for assistant entries, when applicable.</param>
public sealed record ConversationEntry(
    string EntryId,
    string SessionId,
    string? CorrelationId,
    long Sequence,
    DateTimeOffset TimestampUtc,
    ConversationEntryKind Kind,
    string? Text,
    ConversationActionCard? ActionCard = null,
    bool IsCorrection = false,
    LanguageOutcome? Outcome = null,
    DialogueMove? Move = null);

/// <summary>
/// Immutable view of the active conversation history. Entries are session-scoped
/// and retained in memory only; the snapshot contains no durable-store or
/// execution handles.
/// </summary>
/// <param name="SessionId">Active session identifier, or null before the first successful turn.</param>
/// <param name="Entries">Retained history entries in ascending sequence order.</param>
/// <param name="HasPendingQuestion">True while the session awaits a clarification or disambiguation answer.</param>
/// <param name="MaxEntries">Maximum number of entries retained in history.</param>
public sealed record ConversationSnapshot(
    string? SessionId,
    IReadOnlyList<ConversationEntry> Entries,
    bool HasPendingQuestion,
    int MaxEntries);

/// <summary>One progress update emitted while processing a conversation turn.</summary>
/// <param name="Stage">Progress stage.</param>
/// <param name="Message">Safe user-facing status text; never contains raw input.</param>
public sealed record ConversationProgress(
    ConversationProgressStage Stage,
    string Message);

/// <summary>Outcome of one conversation turn together with the updated transcript.</summary>
/// <param name="Interaction">Typed language interaction result.</param>
/// <param name="Snapshot">History snapshot after the turn completed.</param>
public sealed record ConversationTurnResult(
    LanguageInteractionResult Interaction,
    ConversationSnapshot Snapshot);

/// <summary>Outcome of an explicit conversation control action together with the updated transcript.</summary>
/// <param name="Action">Typed session-control result.</param>
/// <param name="Snapshot">History snapshot after the control action completed.</param>
public sealed record ConversationControlResult(
    LanguageSessionActionResult Action,
    ConversationSnapshot Snapshot);
