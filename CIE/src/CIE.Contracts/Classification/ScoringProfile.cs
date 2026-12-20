namespace CIE.Contracts;

/// <summary>
/// Configurable scoring weights. The defaults are the plan's baseline
/// (0.62 pattern / 0.20 keyword / 0.13 example / 0.05 context) plus the
/// negative-evidence and specificity terms the rework requires.
/// </summary>
public sealed record ScoringProfile(
    double Pattern,
    double Keyword,
    double Example,
    double Context,
    double Specificity,
    double SlotCompleteness,
    double NegationPenalty,
    double PastTensePenalty,
    double QuestionPenalty,
    double MinimumScore,
    double AmbiguityMargin)
{
    public static ScoringProfile Default { get; } = new(
        Pattern: 0.62,
        Keyword: 0.20,
        Example: 0.13,
        Context: 0.05,
        Specificity: 0.08,
        SlotCompleteness: 0.10,
        NegationPenalty: 0.60,
        PastTensePenalty: 0.45,
        QuestionPenalty: 0.20,
        MinimumScore: 0.35,
        AmbiguityMargin: 0.08);

    /// <summary>Strict profile: demands stronger evidence before a command is planned.</summary>
    public static ScoringProfile Strict { get; } = Default with
    {
        MinimumScore = 0.55,
        AmbiguityMargin = 0.12,
        NegationPenalty = 0.80,
        QuestionPenalty = 0.35
    };

    /// <summary>Lenient profile: useful for exploration and diagnostics.</summary>
    public static ScoringProfile Lenient { get; } = Default with
    {
        MinimumScore = 0.20,
        AmbiguityMargin = 0.05
    };

    /// <summary>
    /// How similar an example must be before it counts as evidence that the
    /// user is talking about this intent at all. Below this, a shared stop word
    /// ("the", "is") would let an unrelated sentence reach the intent.
    /// </summary>
    public double ExampleSupportThreshold { get; init; } = 0.30;
}
