namespace NOVA.Contracts.Language;

/// <summary>
/// Outcome of interpreting one utterance. A host must be able to distinguish every
/// value; only <see cref="ReadyForPlanning"/> may be accompanied by a
/// <see cref="PlanProposal"/>, and even that proposal carries no execution authority.
/// </summary>
public enum LanguageOutcome
{
    /// <summary>No intent is known for the utterance.</summary>
    Unknown,

    /// <summary>An intent is known, but the utterance is not a command (question, statement). It never plans.</summary>
    Recognized,

    /// <summary>An intent is known and one or more required details are missing; ask the prompt in the current session.</summary>
    NeedsClarification,

    /// <summary>Several intents match with no clear winner; ask the user to choose from the prompt options.</summary>
    NeedsDisambiguation,

    /// <summary>The utterance is an actionable command with every required detail. A proposal may be present.</summary>
    ReadyForPlanning,

    /// <summary>The utterance must not be acted on (for example a negated command).</summary>
    Rejected
}

/// <summary>Confidence level earned by recognition. Never invented by a dialogue layer.</summary>
public enum ConfidenceLevel
{
    /// <summary>No confidence evidence.</summary>
    None,

    /// <summary>Weak or ambiguous evidence.</summary>
    Low,

    /// <summary>Partial evidence, for example a missing or invalid slot.</summary>
    Medium,

    /// <summary>Strong evidence with clear separation between candidates.</summary>
    High
}

/// <summary>The next conversational move the host should take for an interpretation.</summary>
public enum DialogueMove
{
    /// <summary>Nothing to ask or do.</summary>
    None,

    /// <summary>The utterance is a command ready to be handed to NOVA's planning and authorization pipeline.</summary>
    Execute,

    /// <summary>Ask the user for a required slot value.</summary>
    AskForSlot,

    /// <summary>Ask the user to choose between <see cref="DialoguePrompt.Options"/>.</summary>
    Disambiguate,

    /// <summary>Ask the user to clarify the request.</summary>
    Clarify,

    /// <summary>Tell the user the utterance will not be acted on.</summary>
    Rejected
}

/// <summary>Maturity of a <see cref="PlanProposal"/>. Mirrors the language layer's view only.</summary>
public enum PlanProposalStatus
{
    /// <summary>Every required input is present; the proposal may be validated by NOVA.</summary>
    Ready,

    /// <summary>Required inputs are still missing.</summary>
    Incomplete,

    /// <summary>The language layer will not propose actions for this utterance.</summary>
    Rejected
}

/// <summary>Severity of a declarative intent-configuration issue.</summary>
public enum ConfigurationIssueSeverity
{
    /// <summary>Potentially unintended but registrable configuration.</summary>
    Warning,

    /// <summary>Invalid configuration. A document with any error registers nothing.</summary>
    Error
}
