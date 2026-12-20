namespace NOVA.Contracts.Language;

/// <summary>
/// NOVA's typed view of one interpretation. Produced by the language component from
/// a deterministic engine; it describes what the user appears to want and contains
/// no execution authority. Nothing in NOVA may act on an envelope except the
/// plan-validation and authorization pipeline.
/// </summary>
public sealed record InterpretationEnvelope
{
    /// <summary>Schema version stamped on every envelope produced by the current language adapter.</summary>
    public const string CurrentSchemaVersion = "1";

    /// <summary>Version of this envelope contract, so consumers can reject formats they do not know.</summary>
    public string SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Identifier of the NOVA conversation session that produced this interpretation.</summary>
    public required string SessionId { get; init; }

    /// <summary>Correlation identifier for audit and diagnostics. Never derived from user content.</summary>
    public required string CorrelationId { get; init; }

    /// <summary>Original user input, unchanged. Treated as untrusted data.</summary>
    public required string Input { get; init; }

    /// <summary>Normalized form of the input used for matching (case-folded, trimmed).</summary>
    public required string NormalizedText { get; init; }

    /// <summary>What the host should understand from the utterance.</summary>
    public required LanguageOutcome Outcome { get; init; }

    /// <summary>Resolved intent identifier, when an intent was resolved for this turn.</summary>
    public string? IntentId { get; init; }

    /// <summary>Human-readable name of the resolved intent.</summary>
    public string? IntentName { get; init; }

    /// <summary>Recognition score (0..1) of the resolved intent. Zero when nothing was resolved.</summary>
    public double Score { get; init; }

    /// <summary>Confidence assessment earned by recognition, with its reasons.</summary>
    public ConfidenceSnapshot Confidence { get; init; } = ConfidenceSnapshot.None;

    /// <summary>Ranked candidate intents with their evidence. Supplementary; the resolved intent is authoritative.</summary>
    public IReadOnlyList<CandidateScore> Candidates { get; init; } = Array.Empty<CandidateScore>();

    /// <summary>Typed slot values collected so far in the session for the current intent.</summary>
    public IReadOnlyDictionary<string, SlotSnapshot> Slots { get; init; } =
        new Dictionary<string, SlotSnapshot>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Next conversational move the host should take.</summary>
    public DialogueMove Move { get; init; } = DialogueMove.None;

    /// <summary>Question to show or speak when <see cref="Move"/> is not <see cref="DialogueMove.None"/>.</summary>
    public DialoguePrompt? Prompt { get; init; }

    /// <summary>True when this utterance answered a pending question from an earlier turn.</summary>
    public bool IsFollowUp { get; init; }

    /// <summary>Language signals detected in the input.</summary>
    public LanguageSignalSnapshot Language { get; init; } = LanguageSignalSnapshot.Empty;

    /// <summary>
    /// Declarative proposal for NOVA's pipeline to validate. Present only when
    /// <see cref="Outcome"/> is <see cref="LanguageOutcome.ReadyForPlanning"/>.
    /// It is never an approved action and must be checked against the capability
    /// registry and authorization policy before anything runs.
    /// </summary>
    public PlanProposal? ProposedPlan { get; init; }

    /// <summary>Human-readable explanation of how the verdict was reached.</summary>
    public string Explanation { get; init; } = string.Empty;

    /// <summary>True when an intent was resolved for this turn.</summary>
    public bool HasIntent => IntentId is not null;
}

/// <summary>Confidence level, score and reasons reported for an interpretation.</summary>
/// <param name="Level">Confidence level.</param>
/// <param name="Score">Confidence score (0..1).</param>
/// <param name="Reasons">Human-readable reasons supporting the level.</param>
public sealed record ConfidenceSnapshot(
    ConfidenceLevel Level,
    double Score,
    IReadOnlyList<string> Reasons)
{
    /// <summary>No confidence evidence.</summary>
    public static ConfidenceSnapshot None { get; } =
        new(ConfidenceLevel.None, 0, Array.Empty<string>());
}

/// <summary>A ranked intent candidate and the weighted evidence behind its score.</summary>
/// <param name="IntentId">Candidate intent identifier.</param>
/// <param name="Name">Candidate display name.</param>
/// <param name="Score">Candidate score (0..1).</param>
/// <param name="MissingSlots">Required slots still missing for this candidate.</param>
/// <param name="Evidence">Named evidence items that produced the score.</param>
public sealed record CandidateScore(
    string IntentId,
    string Name,
    double Score,
    IReadOnlyList<string> MissingSlots,
    IReadOnlyList<EvidenceItem> Evidence);

/// <summary>One named, weighted piece of scoring evidence.</summary>
/// <param name="Source">Signal that produced the evidence (for example a pattern or context).</param>
/// <param name="Weight">Signed contribution of the evidence to the score.</param>
/// <param name="Detail">Short explanation of the evidence.</param>
public sealed record EvidenceItem(
    string Source,
    double Weight,
    string Detail);

/// <summary>A typed slot value collected in the conversation session.</summary>
/// <param name="Name">Slot name as declared by the intent.</param>
/// <param name="TypeName">Slot type name (for example <c>Application</c> or <c>Number</c>).</param>
/// <param name="Raw">Original value text entered by the user.</param>
/// <param name="Normalized">Normalized value when validation succeeded; otherwise <c>null</c>.</param>
/// <param name="IsValid">Whether the value passed its slot validator.</param>
/// <param name="Error">Validation error when <paramref name="IsValid"/> is false.</param>
public sealed record SlotSnapshot(
    string Name,
    string TypeName,
    string Raw,
    string? Normalized,
    bool IsValid,
    string? Error);

/// <summary>A question or message the host should present for the current move.</summary>
/// <param name="Text">Prompt text. Treat as display-only guidance, not as an action.</param>
/// <param name="SlotName">Slot being requested when the move is <see cref="DialogueMove.AskForSlot"/>.</param>
/// <param name="Options">Choices offered when the move is <see cref="DialogueMove.Disambiguate"/>.</param>
public sealed record DialoguePrompt(
    string Text,
    string? SlotName,
    IReadOnlyList<PromptOption> Options);

/// <summary>One selectable choice in a disambiguation prompt.</summary>
/// <param name="IntentId">Intent identifier the choice resolves to.</param>
/// <param name="Name">Human-readable choice label.</param>
public sealed record PromptOption(
    string IntentId,
    string Name);

/// <summary>
/// Declarative, unverified action proposal. Step action names are <i>proposed</i>
/// capability identifiers; NOVA must reject any that are not in its capability
/// registry and must apply its own authorization before execution.
/// </summary>
/// <param name="ProposalId">Identifier of the proposal within the engine's output.</param>
/// <param name="IntentId">Intent the proposal was built for.</param>
/// <param name="Status">Proposal maturity reported by the language layer.</param>
/// <param name="Steps">Ordered, typed steps.</param>
/// <param name="Confidence">Confidence score of the resolved intent at planning time.</param>
/// <param name="MissingInformation">Required information that was unavailable.</param>
/// <param name="Warnings">Non-fatal warnings reported with the proposal.</param>
public sealed record PlanProposal(
    string ProposalId,
    string IntentId,
    PlanProposalStatus Status,
    IReadOnlyList<PlanProposalStep> Steps,
    double Confidence,
    IReadOnlyList<string> MissingInformation,
    IReadOnlyList<string> Warnings);

/// <summary>
/// One declarative step in a <see cref="PlanProposal"/>. Metadata such as
/// <see cref="Permission"/> and <see cref="Risk"/> are claims by the language
/// configuration and are not trusted until NOVA re-derives them from its registry.
/// </summary>
/// <param name="CapabilityId">Proposed capability identifier. Not validated by the language layer.</param>
/// <param name="Parameters">Typed, named parameter values resolved from slots.</param>
/// <param name="Dependencies">Capability identifiers this step depends on.</param>
/// <param name="Permission">Permission claimed by the intent definition, if any.</param>
/// <param name="Precondition">Precondition text claimed by the intent definition, if any.</param>
/// <param name="ExpectedOutcome">Expected outcome text claimed by the intent definition, if any.</param>
/// <param name="Risk">Risk label claimed by the intent definition, if any.</param>
public sealed record PlanProposalStep(
    string CapabilityId,
    IReadOnlyDictionary<string, string?> Parameters,
    IReadOnlyList<string> Dependencies,
    string? Permission,
    string? Precondition,
    string? ExpectedOutcome,
    string? Risk);

/// <summary>Language signals detected in the input.</summary>
/// <param name="IsNegated">Whether the utterance negates its verb.</param>
/// <param name="IsQuestion">Whether the utterance is a question.</param>
/// <param name="IsCommand">Whether the utterance is an imperative command.</param>
/// <param name="IsConditional">Whether the utterance is conditional ("if ... then ...").</param>
/// <param name="IsPastTense">Whether the utterance describes a past event.</param>
/// <param name="HasPoliteMarker">Whether the utterance contains a politeness marker.</param>
/// <param name="UtteranceKind">Coarse classification of the utterance.</param>
public sealed record LanguageSignalSnapshot(
    bool IsNegated,
    bool IsQuestion,
    bool IsCommand,
    bool IsConditional,
    bool IsPastTense,
    bool HasPoliteMarker,
    string UtteranceKind)
{
    /// <summary>Empty signals for envelopes that carry no input analysis.</summary>
    public static LanguageSignalSnapshot Empty { get; } =
        new(false, false, false, false, false, false, "Unknown");
}
