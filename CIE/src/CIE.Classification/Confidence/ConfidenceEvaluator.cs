using CIE.Classification.Scoring;
using CIE.Contracts;
using CIE.Understanding;

namespace CIE.Classification.Confidence;

public interface IConfidenceEvaluator
{
    ConfidenceAssessment Evaluate(
        IReadOnlyList<CandidateScore> ranked,
        LanguageSignals language,
        ScoringProfile profile,
        IReadOnlyDictionary<string, bool>? slotValidity = null);
}

/// <summary>
/// Decides how much the engine trusts an interpretation. Confidence is not the
/// raw score: it also accounts for candidate separation, slot validity,
/// negation and question form.
/// </summary>
public sealed class ConfidenceEvaluator : IConfidenceEvaluator
{
    public ConfidenceAssessment Evaluate(
        IReadOnlyList<CandidateScore> ranked,
        LanguageSignals language,
        ScoringProfile profile,
        IReadOnlyDictionary<string, bool>? slotValidity = null)
    {
        var reasons = new List<string>();

        if (ranked.Count == 0)
            return ConfidenceAssessment.None("no candidate matched");

        var top = ranked[0];

        if (top.Score < profile.MinimumScore)
        {
            reasons.Add($"best score {top.Score:0.00} below minimum {profile.MinimumScore:0.00}");
            return new ConfidenceAssessment(ConfidenceLevel.None, top.Score, reasons);
        }

        if (top.NegationConflict)
        {
            reasons.Add("utterance negates this intent");
            return new ConfidenceAssessment(ConfidenceLevel.None, top.Score, reasons);
        }

        if (slotValidity is not null && slotValidity.Any(kv => !kv.Value))
        {
            var bad = slotValidity.Where(kv => !kv.Value).Select(kv => kv.Key);
            reasons.Add($"invalid slot value: {string.Join(", ", bad)}");
            return new ConfidenceAssessment(ConfidenceLevel.Low, top.Score, reasons);
        }

        var separation = ranked.Count > 1 ? top.Score - ranked[1].Score : top.Score;
        var ambiguous = ranked.Count > 1 && separation < profile.AmbiguityMargin;

        if (ambiguous)
        {
            reasons.Add($"candidates too close ({top.Score:0.00} vs {ranked[1].Score:0.00})");
            return new ConfidenceAssessment(ConfidenceLevel.Low, top.Score, reasons);
        }

        if (top.MissingSlots.Count > 0)
        {
            reasons.Add($"missing required slot: {string.Join(", ", top.MissingSlots)}");
            return new ConfidenceAssessment(ConfidenceLevel.Medium, top.Score, reasons);
        }

        if (language.IsQuestion)
        {
            reasons.Add("question form: interpretation is informational");
            return new ConfidenceAssessment(ConfidenceLevel.Medium, top.Score, reasons);
        }

        if (language.IsPastTense)
        {
            reasons.Add("past-tense statement: not an actionable command");
            return new ConfidenceAssessment(ConfidenceLevel.Medium, top.Score, reasons);
        }

        if (top.Score >= 0.75 && separation >= profile.AmbiguityMargin * 2)
        {
            reasons.Add("strong pattern evidence with clear separation");
            return new ConfidenceAssessment(ConfidenceLevel.High, top.Score, reasons);
        }

        reasons.Add($"moderate evidence ({top.Score:0.00})");
        return new ConfidenceAssessment(ConfidenceLevel.Medium, top.Score, reasons);
    }
}

public sealed record AmbiguityResolution(
    bool IsAmbiguous,
    IReadOnlyList<CandidateScore> Candidates,
    string? Prompt);

/// <summary>
/// Detects near-ties and produces a structured choice request instead of
/// silently picking whichever intent happened to be first.
/// </summary>
public sealed class AmbiguityResolver
{
    public AmbiguityResolution Resolve(IReadOnlyList<CandidateScore> ranked, ScoringProfile profile, int maxCandidates)
    {
        var viable = ranked.Where(c => c.Score >= profile.MinimumScore).Take(maxCandidates).ToList();

        if (viable.Count < 2)
            return new AmbiguityResolution(false, viable, null);

        var separation = viable[0].Score - viable[1].Score;
        if (separation >= profile.AmbiguityMargin)
            return new AmbiguityResolution(false, viable, null);

        var options = viable.Take(3).Select(c => c.Intent.Name);
        var prompt = $"Did you mean: {string.Join(", ", options)}?";
        return new AmbiguityResolution(true, viable, prompt);
    }
}
