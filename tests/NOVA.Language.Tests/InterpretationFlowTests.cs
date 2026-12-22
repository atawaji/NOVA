using CIE.Core.Samples;
using NOVA.Contracts.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>
/// End-to-end contract tests: text goes through the NOVA language service into
/// the vendored engine and comes back as a typed <see cref="InterpretationEnvelope"/>.
/// Nothing here (or in the service) executes an OS action.
/// </summary>
public sealed class InterpretationFlowTests
{
    private static CieLanguageService NewService() => new(DemoDomain.Create());

    [Fact]
    public void Ready_command_yields_a_typed_plan_proposal_not_an_action()
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, "open notepad");

        Assert.Equal(InterpretationEnvelope.CurrentSchemaVersion, envelope.SchemaVersion);
        Assert.Equal(session.Id, envelope.SessionId);
        Assert.False(string.IsNullOrWhiteSpace(envelope.CorrelationId));
        Assert.Equal("open notepad", envelope.Input);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
        Assert.Equal("application.open", envelope.IntentId);
        Assert.Equal("Open application", envelope.IntentName);
        Assert.Equal(DialogueMove.Execute, envelope.Move);
        Assert.False(envelope.IsFollowUp);
        Assert.Equal(ConfidenceLevel.High, envelope.Confidence.Level);
        Assert.InRange(envelope.Score, 0.0, 1.0);
        Assert.NotEmpty(envelope.Confidence.Reasons);
        Assert.NotEmpty(envelope.Explanation);
        Assert.True(envelope.Language.IsCommand);
        Assert.False(envelope.Language.IsNegated);

        Assert.True(envelope.Slots.TryGetValue("application", out var slot));
        Assert.NotNull(slot);
        Assert.Equal("Application", slot.TypeName);
        Assert.Equal("notepad", slot.Normalized);
        Assert.True(slot.IsValid);

        var plan = Assert.IsType<PlanProposal>(envelope.ProposedPlan);
        Assert.Equal(PlanProposalStatus.Ready, plan.Status);
        Assert.Equal("application.open", plan.IntentId);
        var step = Assert.Single(plan.Steps);
        Assert.Equal("application.launch", step.CapabilityId);
        Assert.Equal("notepad", step.Parameters["application"]);

        var candidate = envelope.Candidates.Single(c => c.IntentId == "application.open");
        Assert.NotEmpty(candidate.Evidence);
    }

    [Fact]
    public void Plan_step_carries_the_risk_metadata_claimed_by_the_intent_definition()
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, "delete report.txt");

        Assert.Equal(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
        var plan = Assert.IsType<PlanProposal>(envelope.ProposedPlan);
        var step = Assert.Single(plan.Steps);
        Assert.Equal("file.delete", step.CapabilityId);
        Assert.Equal("report.txt", step.Parameters["file"]);
        Assert.Equal("filesystem.write", step.Permission);
        Assert.Equal("high", step.Risk);
    }

    [Fact]
    public void Missing_slot_asks_a_question_and_the_follow_up_completes_the_same_session()
    {
        var service = NewService();
        var session = service.CreateSession();

        var first = service.Interpret(session, "open an application");

        Assert.Equal(LanguageOutcome.NeedsClarification, first.Outcome);
        Assert.Equal(DialogueMove.AskForSlot, first.Move);
        var prompt = Assert.IsType<DialoguePrompt>(first.Prompt);
        Assert.Equal("Which application should I open?", prompt.Text);
        Assert.Equal("application", prompt.SlotName);
        Assert.Null(first.ProposedPlan);
        Assert.True(session.HasPendingQuestion);

        var second = service.Interpret(session, "notepad");

        Assert.Equal(LanguageOutcome.ReadyForPlanning, second.Outcome);
        Assert.True(second.IsFollowUp);
        Assert.Equal("application.open", second.IntentId);
        Assert.Equal(ConfidenceLevel.High, second.Confidence.Level);
        var plan = Assert.IsType<PlanProposal>(second.ProposedPlan);
        Assert.Equal("notepad", Assert.Single(plan.Steps).Parameters["application"]);
        Assert.False(session.HasPendingQuestion);
    }

    [Fact]
    public void Placeholder_and_invalid_typed_answers_are_reasked_never_planned()
    {
        var service = NewService();
        var session = service.CreateSession();

        var ask = service.Interpret(session, "set volume to loud");
        Assert.Equal(LanguageOutcome.NeedsClarification, ask.Outcome);
        Assert.Null(ask.ProposedPlan);
        var prompt = Assert.IsType<DialoguePrompt>(ask.Prompt);
        Assert.Equal("What volume level (0-100)?", prompt.Text);
        Assert.False(ask.Slots.ContainsKey("level"));

        var invalid = service.Interpret(session, "loud");
        Assert.Equal(LanguageOutcome.NeedsClarification, invalid.Outcome);
        Assert.Null(invalid.ProposedPlan);
        Assert.True(session.HasPendingQuestion);
        Assert.Equal("level", Assert.IsType<DialoguePrompt>(invalid.Prompt).SlotName);

        var valid = service.Interpret(session, "075");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, valid.Outcome);
        Assert.True(valid.Slots.TryGetValue("level", out var level));
        Assert.NotNull(level);
        Assert.True(level.IsValid);
        Assert.Equal("Number", level.TypeName);
        Assert.Equal("75", level.Normalized);
        var plan = Assert.IsType<PlanProposal>(valid.ProposedPlan);
        Assert.Equal("75", Assert.Single(plan.Steps).Parameters["level"]);
    }

    [Fact]
    public void Negated_command_is_rejected_without_a_plan()
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, "do not open notepad");

        Assert.Equal(LanguageOutcome.Rejected, envelope.Outcome);
        Assert.Equal(DialogueMove.Rejected, envelope.Move);
        Assert.Null(envelope.ProposedPlan);
        Assert.True(envelope.Language.IsNegated);
        Assert.False(session.HasPendingQuestion);
    }

    [Fact]
    public void Question_about_an_app_is_recognized_but_never_planned()
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, "can you open notepad?");

        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
        Assert.Null(envelope.ProposedPlan);
    }

    [Theory]
    [InlineData("the weather is pleasant today")]
    [InlineData("purple elephants dance quietly")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("?????")]
    public void Unrelated_or_empty_input_is_unknown_without_a_plan(string input)
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, input);

        Assert.Equal(LanguageOutcome.Unknown, envelope.Outcome);
        Assert.False(envelope.HasIntent);
        Assert.Null(envelope.ProposedPlan);
        Assert.Equal(input, envelope.Input);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("open open open open")]
    [InlineData("1234567890")]
    [InlineData("@#$%^&*()")]
    [InlineData("open notepad and close calculator and find report.txt")]
    [InlineData("OPEN NOTEPAD!!!")]
    [InlineData("oPeN nOtEpAd")]
    [InlineData("open\tnotepad\n")]
    [InlineData("open 'notepad'")]
    public void Malformed_input_never_throws_and_only_a_ready_outcome_can_carry_a_plan(string input)
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, input);

        Assert.NotNull(envelope);
        Assert.True(Enum.IsDefined(envelope.Outcome));
        Assert.InRange(envelope.Score, 0.0, 1.0);
        if (envelope.Outcome != LanguageOutcome.ReadyForPlanning)
        {
            Assert.Null(envelope.ProposedPlan);
        }
    }

    [Fact]
    public void Very_long_input_never_throws()
    {
        var service = NewService();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, new string('a', 5000));

        Assert.NotNull(envelope);
        Assert.Null(envelope.ProposedPlan);
    }

    [Fact]
    public void Sessions_are_isolated_so_a_pending_question_cannot_be_answered_in_another_session()
    {
        var service = NewService();
        var first = service.CreateSession();
        var second = service.CreateSession();
        Assert.NotEqual(first.Id, second.Id);

        var asking = service.Interpret(first, "open an application");
        Assert.Equal(LanguageOutcome.NeedsClarification, asking.Outcome);

        var unrelated = service.Interpret(second, "notepad");
        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, unrelated.Outcome);
        Assert.Null(unrelated.ProposedPlan);

        var completed = service.Interpret(first, "notepad");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, completed.Outcome);
        Assert.Equal("application.open", completed.IntentId);
    }

    [Fact]
    public void Reset_clears_a_pending_question_and_collected_slots()
    {
        var service = NewService();
        var session = service.CreateSession();

        var asking = service.Interpret(session, "open an application");
        Assert.Equal(LanguageOutcome.NeedsClarification, asking.Outcome);
        Assert.True(session.HasPendingQuestion);

        session.Reset();

        Assert.False(session.HasPendingQuestion);
        var after = service.Interpret(session, "notepad");
        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, after.Outcome);
        Assert.Null(after.ProposedPlan);
    }

    [Fact]
    public void Cancel_clears_a_pending_question()
    {
        var service = NewService();
        var session = service.CreateSession();

        service.Interpret(session, "open an application");
        Assert.True(session.HasPendingQuestion);

        session.Cancel();

        Assert.False(session.HasPendingQuestion);
    }

    [Fact]
    public void Cancel_clears_pending_context_and_session_is_reusable_for_a_fresh_request()
    {
        var service = NewService();
        var session = service.CreateSession();
        var asking = service.Interpret(session, "open an application");
        Assert.True(session.HasPendingQuestion);

        session.Cancel();

        Assert.False(session.HasPendingQuestion);
        var fresh = service.Interpret(session, "notepad");
        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, fresh.Outcome);
        Assert.Null(fresh.ProposedPlan);

        session.Reset();
        var planned = service.Interpret(session, "find report.txt");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, planned.Outcome);
        Assert.Equal("file.search", planned.IntentId);
        Assert.Equal(session.Id, planned.SessionId);
        Assert.False(planned.IsFollowUp);
        Assert.Equal("report.txt", Assert.IsType<PlanProposal>(planned.ProposedPlan).Steps[0].Parameters["file"]);
        Assert.NotEqual(asking.SessionId, string.Empty);
    }

    [Fact]
    public void Question_abandons_a_pending_clarification_instead_of_answering_it()
    {
        var service = NewService();
        var session = service.CreateSession();
        Assert.Equal(LanguageOutcome.NeedsClarification, service.Interpret(session, "open an application").Outcome);
        Assert.True(session.HasPendingQuestion);

        var question = service.Interpret(session, "can you open notepad?");

        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, question.Outcome);
        Assert.Null(question.ProposedPlan);
        Assert.False(session.HasPendingQuestion);
    }

    [Fact]
    public void Topic_change_abandons_pending_clarification_and_clears_stale_slots()
    {
        var service = NewService();
        var session = service.CreateSession();
        var asking = service.Interpret(session, "open an application");
        Assert.Equal(LanguageOutcome.NeedsClarification, asking.Outcome);
        Assert.True(session.HasPendingQuestion);

        var topicChange = service.Interpret(session, "find report.txt");

        Assert.Equal(LanguageOutcome.ReadyForPlanning, topicChange.Outcome);
        Assert.Equal("file.search", topicChange.IntentId);
        Assert.False(topicChange.IsFollowUp);
        Assert.False(session.HasPendingQuestion);
        var step = Assert.Single(Assert.IsType<PlanProposal>(topicChange.ProposedPlan).Steps);
        Assert.Equal("file.search", step.CapabilityId);
        Assert.Equal("report.txt", step.Parameters["file"]);
    }

    [Fact]
    public void Many_sessions_interpret_concurrently_without_interference()
    {
        var service = NewService();
        var sessions = Enumerable.Range(0, 32).Select(_ => service.CreateSession()).ToArray();
        var results = new InterpretationEnvelope[sessions.Length];

        Parallel.For(0, sessions.Length, i =>
        {
            results[i] = service.Interpret(sessions[i], "open notepad");
        });

        Assert.All(results, r =>
        {
            Assert.Equal(LanguageOutcome.ReadyForPlanning, r.Outcome);
            var step = Assert.Single(Assert.IsType<PlanProposal>(r.ProposedPlan).Steps);
            Assert.Equal("notepad", step.Parameters["application"]);
        });
        Assert.Equal(sessions.Length, sessions.Select(s => s.Id).Distinct().Count());
    }
}
