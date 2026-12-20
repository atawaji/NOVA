using CIE.Contracts;
using NOVA.Contracts.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>
/// Contract tests for the CIE -> NOVA mapping using hand-built engine results.
/// These cover defensive rules that the public engine API does not produce on its own.
/// </summary>
public sealed class MapperTests
{
    private static InterpretationResult ResultFor(InterpretationOutcome outcome, ActionPlan? plan = null) => new()
    {
        Input = "x",
        NormalizedText = "x",
        Outcome = outcome,
        Plan = plan
    };

    private static ActionPlan ReadyPlan() => new(
        "proposal-1",
        "demo.intent",
        PlanStatus.Ready,
        new[]
        {
            new PlanStep(
                "cap.thing.run",
                new Dictionary<string, string?> { ["k"] = "v" },
                new[] { "cap.prep" },
                "demo.permission",
                "precondition",
                "expected",
                "risk-label")
        },
        0.9,
        new[] { "none" },
        new[] { "note" });

    [Theory]
    [InlineData(InterpretationOutcome.Unknown)]
    [InlineData(InterpretationOutcome.Recognized)]
    [InlineData(InterpretationOutcome.NeedsClarification)]
    [InlineData(InterpretationOutcome.NeedsDisambiguation)]
    [InlineData(InterpretationOutcome.Rejected)]
    public void Plan_is_suppressed_unless_the_outcome_is_ready_for_planning(InterpretationOutcome outcome)
    {
        var result = ResultFor(outcome, ReadyPlan());

        var envelope = InterpretationMapper.ToEnvelope(result, "session-1", "corr-1");

        Assert.Null(envelope.ProposedPlan);
        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
    }

    [Fact]
    public void Ready_outcome_maps_every_plan_field()
    {
        var envelope = InterpretationMapper.ToEnvelope(
            ResultFor(InterpretationOutcome.ReadyForPlanning, ReadyPlan()), "session-1", "corr-1");

        Assert.Equal("session-1", envelope.SessionId);
        Assert.Equal("corr-1", envelope.CorrelationId);
        var plan = Assert.IsType<PlanProposal>(envelope.ProposedPlan);
        Assert.Equal("proposal-1", plan.ProposalId);
        Assert.Equal("demo.intent", plan.IntentId);
        Assert.Equal(PlanProposalStatus.Ready, plan.Status);
        Assert.Equal(0.9, plan.Confidence);
        Assert.Equal(new[] { "none" }, plan.MissingInformation);
        Assert.Equal(new[] { "note" }, plan.Warnings);

        var step = Assert.Single(plan.Steps);
        Assert.Equal("cap.thing.run", step.CapabilityId);
        Assert.Equal("v", step.Parameters["k"]);
        Assert.Equal(new[] { "cap.prep" }, step.Dependencies);
        Assert.Equal("demo.permission", step.Permission);
        Assert.Equal("precondition", step.Precondition);
        Assert.Equal("expected", step.ExpectedOutcome);
        Assert.Equal("risk-label", step.Risk);
    }

    [Fact]
    public void Disambiguation_turn_maps_prompt_and_candidate_options()
    {
        var candidates = new[]
        {
            new IntentCandidate("a", "Alpha", 0.51, Array.Empty<ScoreEvidence>(), Array.Empty<string>()),
            new IntentCandidate("b", "Beta", 0.49, Array.Empty<ScoreEvidence>(), Array.Empty<string>())
        };
        var turn = new DialogueTurn(
            DialogueAction.Disambiguate,
            null,
            "Which did you mean?",
            null,
            candidates,
            new Dictionary<string, SlotValue>(),
            IsFollowUp: false,
            new ConfidenceAssessment(CIE.Contracts.ConfidenceLevel.Low, 0.51, new[] { "near tie" }));
        var result = new InterpretationResult
        {
            Input = "do it",
            NormalizedText = "do it",
            Outcome = InterpretationOutcome.NeedsDisambiguation,
            Turn = turn,
            Confidence = new ConfidenceAssessment(CIE.Contracts.ConfidenceLevel.Low, 0.51, new[] { "near tie" })
        };

        var envelope = InterpretationMapper.ToEnvelope(result, "s", "c");

        Assert.Equal(LanguageOutcome.NeedsDisambiguation, envelope.Outcome);
        Assert.Equal(DialogueMove.Disambiguate, envelope.Move);
        var prompt = Assert.IsType<DialoguePrompt>(envelope.Prompt);
        Assert.Equal("Which did you mean?", prompt.Text);
        Assert.Equal(new[] { "a", "b" }, prompt.Options.Select(o => o.IntentId).ToArray());
        Assert.Equal(new[] { "Alpha", "Beta" }, prompt.Options.Select(o => o.Name).ToArray());
        Assert.Equal(NOVA.Contracts.Language.ConfidenceLevel.Low, envelope.Confidence.Level);
        Assert.Equal(0.51, envelope.Confidence.Score);
        Assert.Equal(new[] { "near tie" }, envelope.Confidence.Reasons);
    }

    [Theory]
    [InlineData(DialogueAction.None, DialogueMove.None)]
    [InlineData(DialogueAction.Execute, DialogueMove.Execute)]
    [InlineData(DialogueAction.AskForSlot, DialogueMove.AskForSlot)]
    [InlineData(DialogueAction.Disambiguate, DialogueMove.Disambiguate)]
    [InlineData(DialogueAction.Clarify, DialogueMove.Clarify)]
    [InlineData(DialogueAction.Rejected, DialogueMove.Rejected)]
    public void Every_dialogue_action_maps_to_its_nova_move(DialogueAction action, DialogueMove expected)
    {
        var turn = new DialogueTurn(
            action,
            null,
            action == DialogueAction.None ? null : "prompt text",
            action == DialogueAction.AskForSlot ? "slotName" : null,
            Array.Empty<IntentCandidate>(),
            new Dictionary<string, SlotValue>(),
            IsFollowUp: true,
            Confidence: null);
        var result = new InterpretationResult
        {
            Input = "x",
            NormalizedText = "x",
            Outcome = InterpretationOutcome.ReadyForPlanning,
            Turn = turn
        };

        var envelope = InterpretationMapper.ToEnvelope(result, "s", "c");

        Assert.Equal(expected, envelope.Move);
        Assert.True(envelope.IsFollowUp);
        if (action == DialogueAction.AskForSlot)
        {
            var prompt = Assert.IsType<DialoguePrompt>(envelope.Prompt);
            Assert.Equal("slotName", prompt.SlotName);
        }
    }

    [Fact]
    public void Unknown_engine_outcome_fails_loudly_instead_of_being_guessed()
    {
        var result = ResultFor((InterpretationOutcome)999);

        Assert.Throws<InvalidOperationException>(
            () => InterpretationMapper.ToEnvelope(result, "s", "c"));
    }
}
