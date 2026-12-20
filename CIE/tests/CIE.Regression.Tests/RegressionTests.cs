using CIE.Contracts;
using CIE.Core.Engine;
using CIE.Core.Samples;
using Xunit;

namespace CIE.Regression.Tests;

/// <summary>
/// Locked-in behaviour from the original engine. These must never change
/// silently: they are the contract the rework promised to preserve.
/// </summary>
public sealed class RegressionTests
{
    private static IntentEngine Engine() => DemoDomain.Create();

    [Theory]
    [InlineData("open notepad", "application.open")]
    [InlineData("launch notepad", "application.open")]
    [InlineData("start notepad", "application.open")]
    [InlineData("close notepad", "application.close")]
    [InlineData("quit notepad", "application.close")]
    [InlineData("find report.txt", "file.search")]
    [InlineData("delete report.txt", "file.delete")]
    [InlineData("set volume to 50", "system.volume")]
    public void Baseline_phrases_still_map_to_their_intent(string input, string expected)
    {
        var engine = Engine();

        var result = engine.Interpret(input, engine.CreateSession());

        Assert.Equal(expected, result.IntentId);
    }

    [Fact]
    public void Empty_input_is_handled_without_throwing()
    {
        var engine = Engine();

        var result = engine.Interpret("", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.Unknown, result.Outcome);
    }

    [Fact]
    public void Whitespace_only_input_is_handled_without_throwing()
    {
        var engine = Engine();

        var result = engine.Interpret("     \t  ", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.Unknown, result.Outcome);
    }

    [Fact]
    public void Null_input_is_handled_without_throwing()
    {
        var engine = Engine();

        var result = engine.Interpret(null!, engine.CreateSession());

        Assert.Equal(InterpretationOutcome.Unknown, result.Outcome);
    }

    [Fact]
    public void Unrelated_sentence_does_not_match_anything()
    {
        var engine = Engine();

        var result = engine.Interpret("the weather is pleasant today", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.Unknown, result.Outcome);
        Assert.Null(result.IntentId);
    }

    [Fact]
    public void Scores_are_deterministic_across_repeated_runs()
    {
        var engine = Engine();
        var scores = new List<double>();

        for (var i = 0; i < 5; i++)
        {
            var result = engine.Interpret("open notepad", engine.CreateSession());
            scores.Add(result.Score);
        }

        Assert.Single(scores.Distinct());
    }

    [Fact]
    public void Interpretation_never_mutates_the_engine_intents()
    {
        var engine = Engine();
        var before = engine.Intents.Count;

        engine.Interpret("open notepad", engine.CreateSession());
        engine.Interpret("delete report.txt", engine.CreateSession());

        Assert.Equal(before, engine.Intents.Count);
    }
}
