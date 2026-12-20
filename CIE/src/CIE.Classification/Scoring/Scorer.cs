using CIE.Contracts;
using CIE.Entities.Extraction;
using CIE.Intents.Matching;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using CIE.Understanding.Negation;

namespace CIE.Classification.Scoring;

public sealed record CandidateScore(
    IntentDefinition Intent,
    double Score,
    IReadOnlyList<ScoreEvidence> Evidence,
    IReadOnlyDictionary<string, string> Slots,
    IReadOnlyList<string> MissingSlots,
    bool NegationConflict);

public interface IScorer
{
    CandidateScore Score(
        IntentDefinition intent,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        LanguageSignals language,
        IReadOnlyList<string> recentIntents,
        IReadOnlySet<string>? ignoredWords = null);
}

/// <summary>
/// Turns independent recognition strategies into weighted evidence. Strategies
/// never decide the winner; they only contribute evidence, and the ranking
/// layer picks the best candidate.
/// </summary>
public sealed class Scorer : IScorer
{
    private readonly IPatternMatcher _matcher;
    private readonly ScoringProfile _profile;

    public Scorer(IPatternMatcher matcher, ScoringProfile profile)
    {
        _matcher = matcher;
        _profile = profile;
    }

    public CandidateScore Score(
        IntentDefinition intent,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        LanguageSignals language,
        IReadOnlyList<string> recentIntents,
        IReadOnlySet<string>? ignoredWords = null)
    {
        var evidence = new List<ScoreEvidence>();
        var slots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var score = 0.0;
        var negationConflict = false;

        // --- strategy 1: pattern matching ----------------------------------
        var best = BestPattern(intent, tokens, entities, ignoredWords);
        if (best is not null)
        {
            var patternScore = Math.Min(1.0, best.Score * best.Pattern.Weight);
            score += patternScore * _profile.Pattern;
            evidence.Add(new ScoreEvidence("pattern", patternScore * _profile.Pattern, best.Pattern.ToString()));

            foreach (var (key, value) in best.Slots) slots[key] = value;

            var specificity = Math.Min(1.0, best.Specificity / 4.0);
            score += specificity * _profile.Specificity;
            evidence.Add(new ScoreEvidence("specificity", specificity * _profile.Specificity, $"{best.Specificity} parts"));
        }

        // --- strategy 2: keyword coverage ----------------------------------
        if (intent.Keywords.Count > 0)
        {
            var words = tokens.Where(t => t.IsWord).Select(t => t.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hits = intent.Keywords.Count(k => words.Contains(k));
            if (hits > 0)
            {
                var coverage = Math.Min(1.0, (double)hits / intent.Keywords.Count);
                score += coverage * _profile.Keyword;
                evidence.Add(new ScoreEvidence("keyword", coverage * _profile.Keyword, $"{hits}/{intent.Keywords.Count}"));
            }
        }

        // --- strategy 3: example similarity --------------------------------
        if (intent.Examples.Count > 0)
        {
            var input = string.Join(' ', tokens.Where(t => t.IsWord).Select(t => t.Text));
            var bestSimilarity = 0.0;
            foreach (var example in intent.Examples)
            {
                var similarity = Jaccard(input, example);
                if (similarity > bestSimilarity) bestSimilarity = similarity;
            }

            if (bestSimilarity >= _profile.ExampleSupportThreshold)
            {
                score += bestSimilarity * _profile.Example;
                evidence.Add(new ScoreEvidence("example", bestSimilarity * _profile.Example, $"similarity {bestSimilarity:0.00}"));
            }
        }

        // --- strategy 4: conversation context ------------------------------
        // Context may only reinforce an intent that already matched something.
        // On its own it must never make an unrelated sentence look like a command.
        if (best is not null && recentIntents.Count > 0 &&
            recentIntents[0].Equals(intent.Id, StringComparison.OrdinalIgnoreCase))
        {
            score += _profile.Context;
            evidence.Add(new ScoreEvidence("context", _profile.Context, "same as previous intent"));
        }

        // --- slot completeness ---------------------------------------------
        var missing = intent.RequiredSlots
            .Where(s => !slots.ContainsKey(s.Name))
            .Select(s => s.Name)
            .ToList();

        if (intent.RequiredSlots.Any())
        {
            var filled = intent.RequiredSlots.Count() - missing.Count;
            var completeness = (double)filled / intent.RequiredSlots.Count();
            score += completeness * _profile.SlotCompleteness;
            evidence.Add(new ScoreEvidence("slots", completeness * _profile.SlotCompleteness, $"{filled}/{intent.RequiredSlots.Count()}"));
        }

        // --- negative evidence ---------------------------------------------
        if (language.IsNegated && best is not null)
        {
            // The utterance negates something this intent would do.
            negationConflict = true;
            score -= _profile.NegationPenalty;
            evidence.Add(new ScoreEvidence("negation", -_profile.NegationPenalty, "negated utterance"));
        }

        if (language.IsPastTense && best is not null)
        {
            score -= _profile.PastTensePenalty;
            evidence.Add(new ScoreEvidence("tense", -_profile.PastTensePenalty, "past-tense statement"));
        }

        if (language.IsQuestion && best is not null)
        {
            score -= _profile.QuestionPenalty;
            evidence.Add(new ScoreEvidence("question", -_profile.QuestionPenalty, "question form"));
        }

        // --- priority -------------------------------------------------------
        score *= intent.Priority;

        return new CandidateScore(
            intent,
            Math.Clamp(score, 0.0, 1.0),
            evidence,
            slots,
            missing,
            negationConflict);
    }

    private PatternMatchResult? BestPattern(
        IntentDefinition intent,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        IReadOnlySet<string>? ignoredWords)
    {
        PatternMatchResult? best = null;
        foreach (var pattern in intent.Patterns)
        {
            if (pattern.Negated) continue;
            var match = _matcher.Match(pattern, tokens, entities, ignoredWords);
            if (match is null) continue;
            if (best is null || match.Score > best.Score) best = match;
        }

        return best;
    }

    private static double Jaccard(string a, string b)
    {
        var sa = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sb = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (sa.Count == 0 || sb.Count == 0) return 0;

        var intersection = sa.Intersect(sb, StringComparer.OrdinalIgnoreCase).Count();
        var union = sa.Union(sb, StringComparer.OrdinalIgnoreCase).Count();
        return union == 0 ? 0 : (double)intersection / union;
    }
}
