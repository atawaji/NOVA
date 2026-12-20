using CIE.Contracts;
using CIE.Core.Samples;
using CIE.Core.Engine;
using CIE.Core.Sessions;
using Xunit;

namespace CIE.Understanding.Tests;

/// <summary>
/// Module 7 acceptance: the same vocabulary must not produce the same result
/// for commands, negations, questions and past-tense statements.
/// </summary>
public class UnderstandingTests
{
    private static IIntentEngine Engine() => DemoDomain.Create();

    [Fact]
    public void Command_opens_the_application()
    {
        var engine = Engine();
        var result = engine.Interpret("open notepad", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.ReadyForPlanning, result.Outcome);
        Assert.Equal("application.open", result.IntentId);
        Assert.Equal(CIE.Contracts.UtteranceKind.Command, result.Language.Kind);
        Assert.NotNull(result.Plan);
    }

    [Fact]
    public void Polite_command_is_still_a_command()
    {
        var engine = Engine();
        var result = engine.Interpret("please open notepad", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.ReadyForPlanning, result.Outcome);
        Assert.True(result.Language.HasPoliteMarker);
    }

    [Fact]
    public void Question_is_recognized_but_not_planned()
    {
        var engine = Engine();
        var result = engine.Interpret("can you open notepad?", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.Recognized, result.Outcome);
        Assert.True(result.Language.IsQuestion);
        Assert.Null(result.Plan);
    }

    [Fact]
    public void Negated_command_is_rejected()
    {
        var engine = Engine();
        var result = engine.Interpret("do not open notepad", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.Rejected, result.Outcome);
        Assert.True(result.Language.IsNegated);
        Assert.Null(result.Plan);
    }

    [Fact]
    public void Past_tense_statement_is_not_a_command()
    {
        var engine = Engine();
        var result = engine.Interpret("i opened notepad yesterday", engine.CreateSession());

        Assert.True(result.Language.IsPastTense);
        Assert.Null(result.Plan);
    }

    [Fact]
    public void Why_question_maps_to_status_intent()
    {
        var engine = Engine();
        var result = engine.Interpret("why is notepad open?", engine.CreateSession());

        Assert.Equal("application.status", result.IntentId);
        Assert.True(result.Language.IsQuestion);
        Assert.Null(result.Plan);
    }

    [Fact]
    public void The_nine_plan_examples_do_not_all_produce_the_same_result()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        var outcomes = new[]
        {
            "open notepad",
            "please open notepad",
            "can you open notepad?",
            "do not open notepad",
            "why is notepad open?",
            "i opened notepad yesterday",
            "open an application",
            "open the wrong application"
        }.Select(input => engine.Interpret(input, engine.CreateSession()).Outcome).ToList();

        Assert.True(outcomes.Distinct().Count() >= 3, $"expected varied outcomes, got: {string.Join(", ", outcomes)}");
    }
}
