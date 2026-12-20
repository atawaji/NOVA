using CIE.Classification.Confidence;
using CIE.Classification.Scoring;
using CIE.Contracts;
using CIE.Core.Samples;
using CIE.Core.Engine;
using CIE.Core.Sessions;
using Xunit;

namespace CIE.Classification.Tests;

public class ScoringTests
{
    private static IIntentEngine Engine(ScoringProfile? profile = null) =>
        DemoDomain.Create(new EngineOptions { Scoring = profile ?? ScoringProfile.Default });

    [Fact]
    public void Candidates_are_ranked_and_carry_evidence()
    {
        var engine = Engine();
        var result = engine.Interpret("open notepad", engine.CreateSession());

        Assert.NotEmpty(result.Candidates);
        Assert.Equal("application.open", result.Candidates[0].IntentId);
        Assert.NotEmpty(result.Candidates[0].Evidence);
        Assert.True(result.Candidates[0].Score >= result.Candidates[^1].Score);
    }

    [Fact]
    public void Explanation_is_human_readable()
    {
        var engine = Engine();
        var result = engine.Interpret("open notepad", engine.CreateSession());

        Assert.Contains("application.open", result.Explanation);
        Assert.Contains("pattern", result.Explanation);
    }

    [Fact]
    public void Context_alone_cannot_make_an_unrelated_sentence_confident()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        engine.Interpret("open notepad", session);
        var result = engine.Interpret("the weather is nice today", session);

        Assert.NotEqual(InterpretationOutcome.ReadyForPlanning, result.Outcome);
        Assert.True(result.Score < 0.5);
    }

    [Fact]
    public void Strict_profile_raises_the_bar()
    {
        var lenient = Engine(ScoringProfile.Lenient);
        var strict = Engine(ScoringProfile.Strict);

        var lenientResult = lenient.Interpret("notepad", lenient.CreateSession());
        var strictResult = strict.Interpret("notepad", strict.CreateSession());

        Assert.True(lenientResult.Score >= strictResult.Score || strictResult.Outcome == InterpretationOutcome.Unknown);
    }

    [Fact]
    public void Scores_are_normalized_between_zero_and_one()
    {
        var engine = Engine();
        foreach (var input in new[] { "open notepad", "find a file", "shut down the computer", "help" })
        {
            var result = engine.Interpret(input, engine.CreateSession());
            Assert.InRange(result.Score, 0.0, 1.0);
            Assert.All(result.Candidates, c => Assert.InRange(c.Score, 0.0, 1.0));
        }
    }

    [Fact]
    public void Negation_produces_negative_evidence()
    {
        var engine = Engine();
        var result = engine.Interpret("do not open notepad", engine.CreateSession());

        var evidence = result.Candidates.SelectMany(c => c.Evidence).ToList();
        Assert.Contains(evidence, e => e.Source == "negation" && e.Weight < 0);
    }
}

public class ConfidenceTests
{
    private readonly IConfidenceEvaluator _evaluator = new ConfidenceEvaluator();

    [Fact]
    public void No_candidates_means_no_confidence()
    {
        var result = _evaluator.Evaluate(Array.Empty<CandidateScore>(), CIE.Contracts.LanguageSignals.Empty, ScoringProfile.Default);
        Assert.Equal(ConfidenceLevel.None, result.Level);
    }

    [Fact]
    public void Near_ties_are_low_confidence()
    {
        var ranked = new List<CandidateScore>
        {
            Candidate("a", 0.70),
            Candidate("b", 0.68)
        };

        var result = _evaluator.Evaluate(ranked, CIE.Contracts.LanguageSignals.Empty, ScoringProfile.Default);
        Assert.Equal(ConfidenceLevel.Low, result.Level);
        Assert.Contains(result.Reasons, r => r.Contains("too close"));
    }

    [Fact]
    public void Missing_slots_are_medium_confidence()
    {
        var ranked = new List<CandidateScore> { Candidate("a", 0.90, missing: new[] { "application" }) };
        var result = _evaluator.Evaluate(ranked, CIE.Contracts.LanguageSignals.Empty, ScoringProfile.Default);

        Assert.Equal(ConfidenceLevel.Medium, result.Level);
        Assert.Contains(result.Reasons, r => r.Contains("missing required slot"));
    }

    [Fact]
    public void Strong_clear_match_is_high_confidence()
    {
        var ranked = new List<CandidateScore> { Candidate("a", 0.95), Candidate("b", 0.20) };
        var result = _evaluator.Evaluate(ranked, CIE.Contracts.LanguageSignals.Empty, ScoringProfile.Default);

        Assert.Equal(ConfidenceLevel.High, result.Level);
    }

    [Fact]
    public void Ambiguity_resolver_returns_a_choice_request()
    {
        var ranked = new List<CandidateScore> { Candidate("a", 0.80), Candidate("b", 0.78) };
        var resolution = new AmbiguityResolver().Resolve(ranked, ScoringProfile.Default, 5);

        Assert.True(resolution.IsAmbiguous);
        Assert.Contains("Did you mean", resolution.Prompt);
    }

    [Fact]
    public void Clear_winner_is_not_ambiguous()
    {
        var ranked = new List<CandidateScore> { Candidate("a", 0.90), Candidate("b", 0.40) };
        var resolution = new AmbiguityResolver().Resolve(ranked, ScoringProfile.Default, 5);

        Assert.False(resolution.IsAmbiguous);
    }

    private static CandidateScore Candidate(string id, double score, IReadOnlyList<string>? missing = null) =>
        new(
            new IntentDefinition { Id = id, Name = id },
            score,
            new[] { new ScoreEvidence("pattern", score, "test") },
            new Dictionary<string, string>(),
            missing ?? Array.Empty<string>(),
            false);
}
