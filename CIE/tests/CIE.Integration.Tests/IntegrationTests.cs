using CIE.Contracts;
using CIE.Core.Samples;
using CIE.Core.Engine;
using CIE.Core.Sessions;
using Xunit;

namespace CIE.Integration.Tests;

/// <summary>
/// End-to-end pipeline and regression coverage: the behaviours the rework plan
/// requires to keep working.
/// </summary>
public class IntegrationTests
{
    [Theory]
    [InlineData("open notepad", "application.open")]
    [InlineData("please open notepad", "application.open")]
    [InlineData("launch notepad", "application.open")]
    [InlineData("start notepad", "application.open")]
    [InlineData("close notepad", "application.close")]
    [InlineData("quit notepad", "application.close")]
    [InlineData("shut down the computer", "system.shutdown")]
    [InlineData("help", "help")]
    public void Regression_phrases_map_to_expected_intents(string input, string expected)
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret(input, engine.CreateSession());

        Assert.Equal(expected, result.IntentId);
    }

    [Fact]
    public void Full_pipeline_exposes_every_stage()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret("open notepad", engine.CreateSession());

        Assert.Equal("open notepad", result.NormalizedText);
        Assert.NotEmpty(result.Candidates);
        Assert.NotEmpty(result.Confidence.Reasons);
        Assert.NotNull(result.Turn);
        Assert.NotNull(result.Plan);
        Assert.NotEmpty(result.Explanation);
    }

    [Fact]
    public void Entities_are_exposed_for_typed_input()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret("send an email to bob@example.com", engine.CreateSession());

        Assert.Contains(result.Entities, e => e.Type == "email" && e.Value == "bob@example.com");
    }

    [Fact]
    public void Multi_turn_slot_filling_completes_the_request()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        var first = engine.Interpret("open an application", session);
        Assert.Equal(InterpretationOutcome.NeedsClarification, first.Outcome);
        Assert.Equal("Which application should I open?", first.Turn!.Prompt);

        var second = engine.Interpret("notepad", session);
        Assert.Equal(InterpretationOutcome.ReadyForPlanning, second.Outcome);
        Assert.Equal("notepad", second.Plan!.Steps.Single().Parameters["application"]);
    }

    [Fact]
    public void Invalid_typed_answer_is_rejected_and_re_asked()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        engine.Interpret("set volume to", session);
        var invalid = engine.Interpret("loud", session);

        Assert.Equal(InterpretationOutcome.NeedsClarification, invalid.Outcome);
        Assert.Contains("number", invalid.Turn!.Prompt);
    }

    [Fact]
    public void Valid_typed_answer_is_normalized()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        engine.Interpret("set volume to", session);
        var answer = engine.Interpret("75", session);

        Assert.Equal(InterpretationOutcome.ReadyForPlanning, answer.Outcome);
        Assert.Equal("75", answer.Slots["level"].Normalized);
    }

    [Fact]
    public void Cancellation_resets_the_conversation()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        engine.Interpret("open an application", session);
        Assert.True(session.HasPendingQuestion);

        session.Cancel();

        Assert.False(session.HasPendingQuestion);
        Assert.Empty(session.History);
    }

    [Fact]
    public void Reset_clears_history_and_slots()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        engine.Interpret("open notepad", session);
        session.Reset();

        Assert.Empty(session.History);
        Assert.False(session.HasPendingQuestion);
    }

    [Fact]
    public void Session_variables_are_isolated()
    {
        var engine = DemoDomain.Create();
        var a = engine.CreateSession("a");
        var b = engine.CreateSession("b");

        a.SetVariable("user", "alice");

        Assert.Equal("alice", a.Variables["user"]);
        Assert.False(b.Variables.ContainsKey("user"));
    }

    [Fact]
    public void Cancellation_token_is_respected()
    {
        var engine = DemoDomain.Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            engine.Interpret("open notepad", engine.CreateSession(), cts.Token));
    }

    [Fact]
    public void Session_from_another_engine_is_rejected()
    {
        var engineA = DemoDomain.Create();
        var engineB = DemoDomain.Create();
        var foreign = engineB.CreateSession();

        Assert.Throws<ArgumentException>(() => engineA.Interpret("open notepad", foreign));
    }
}

public class FuzzTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("?????")]
    [InlineData("...")]
    [InlineData("open")]
    [InlineData("open open open open")]
    [InlineData("notepad")]
    [InlineData("1234567890")]
    [InlineData("@#$%^&*()")]
    [InlineData("open notepad and close calculator and find report.txt")]
    [InlineData("OPEN NOTEPAD!!!")]
    [InlineData("oPeN nOtEpAd")]
    [InlineData("open\tnotepad\n")]
    [InlineData("open 'notepad'")]
    public void Malformed_input_never_throws(string input)
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret(input, engine.CreateSession());

        Assert.NotNull(result);
        Assert.InRange(result.Score, 0.0, 1.0);
    }

    [Fact]
    public void Very_long_input_never_throws()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret(new string('a', 5000), engine.CreateSession());

        Assert.NotNull(result);
        Assert.InRange(result.Score, 0.0, 1.0);
    }

    [Fact]
    public void Null_input_is_tolerated()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret(null!, engine.CreateSession());

        Assert.Equal(string.Empty, result.NormalizedText);
        Assert.Equal(InterpretationOutcome.Unknown, result.Outcome);
    }

    [Fact]
    public void Long_conversation_stays_stable()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        for (var i = 0; i < 200; i++)
        {
            var result = engine.Interpret(i % 2 == 0 ? "open notepad" : "find a file", session);
            Assert.NotNull(result);
        }

        Assert.True(session.History.Count <= 200);
    }
}
