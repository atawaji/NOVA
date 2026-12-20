
namespace CIE.Contracts;

/// <summary>The six states an external consumer must be able to distinguish.</summary>
public enum InterpretationOutcome
{
    Unknown,
    Recognized,
    NeedsClarification,
    NeedsDisambiguation,
    ReadyForPlanning,
    Rejected
}

public enum DialogueAction
{
    None,
    Execute,
    AskForSlot,
    Disambiguate,
    Clarify,
    Rejected
}

public enum ConfidenceLevel
{
    None,
    Low,
    Medium,
    High
}

public sealed record ConfidenceAssessment(
    ConfidenceLevel Level,
    double Score,
    IReadOnlyList<string> Reasons)
{
    public static ConfidenceAssessment None(params string[] reasons) =>
        new(ConfidenceLevel.None, 0, reasons);

    public override string ToString() => $"{Level} ({Score:0.00})";
}

/// <summary>A typed slot value; <see cref="IsValid"/> is false when a typed answer failed validation.</summary>
public sealed record SlotValue(
    string Name,
    SlotType Type,
    string Raw,
    string? Normalized,
    bool IsValid,
    string? Error)
{
    public override string ToString() => $"{Name}={Normalized ?? Raw}";
}

public sealed record ScoreEvidence(string Source, double Weight, string Detail)
{
    public override string ToString() => $"{Source} {Weight:+0.00;-0.00;0.00} ({Detail})";
}

public sealed record IntentCandidate(
    string IntentId,
    string Name,
    double Score,
    IReadOnlyList<ScoreEvidence> Evidence,
    IReadOnlyList<string> MissingSlots)
{
    public override string ToString() => $"{IntentId}:{Score:0.00}";
}

/// <summary>The next conversational move the host application should take.</summary>
public sealed record DialogueTurn(
    DialogueAction Action,
    string? IntentId,
    string? Prompt,
    string? MissingSlot,
    IReadOnlyList<IntentCandidate> Candidates,
    IReadOnlyDictionary<string, SlotValue> Slots,
    bool IsFollowUp,
    ConfidenceAssessment? Confidence);

public sealed class InterpretationResult
{
    public required string Input { get; init; }

    public required string NormalizedText { get; init; }

    public InterpretationOutcome Outcome { get; init; } = InterpretationOutcome.Unknown;

    public string? IntentId { get; init; }

    public string? IntentName { get; init; }

    /// <summary>
    /// The recognition score of the intent that was RESOLVED for this turn.
    /// For a completed follow-up the answer text itself ("75") matches nothing,
    /// so this is the score earned when the intent was recognised, never the
    /// top-ranked candidate of the answer utterance.
    /// </summary>
    public double Score { get; init; }

    public ConfidenceAssessment Confidence { get; init; } = ConfidenceAssessment.None();

    public IReadOnlyList<IntentCandidate> Candidates { get; init; } = Array.Empty<IntentCandidate>();

    public IReadOnlyDictionary<string, SlotValue> Slots { get; init; } =
        new Dictionary<string, SlotValue>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<EntityMatch> Entities { get; init; } = Array.Empty<EntityMatch>();

    public LanguageSignals Language { get; init; } = LanguageSignals.Empty;

    public DialogueTurn? Turn { get; init; }

    public ActionPlan? Plan { get; init; }

    public string Explanation { get; init; } = "";

    public IReadOnlyList<DiagnosticEvent> Diagnostics { get; init; } = Array.Empty<DiagnosticEvent>();

    public bool HasIntent => IntentId is not null;
}

public sealed record DiagnosticEvent(DateTimeOffset Timestamp, string Category, string Message, string? Detail = null);

public sealed class EngineDiagnosticsSnapshot
{
    public long Interpretations { get; init; }

    public long Rejected { get; init; }

    public long Ambiguous { get; init; }

    public long PlansCreated { get; init; }

    public IReadOnlyList<DiagnosticEvent> Recent { get; init; } = Array.Empty<DiagnosticEvent>();
}
