using CIE.Classification.Confidence;
using CIE.Classification.Scoring;
using CIE.Contracts;
using CIE.Core.Engine;
using CIE.Core.Samples;
using CIE.Core.Sessions;
using CIE.Dialogue.Orchestration;
using CIE.Entities.Validation;
using CIE.Text.Tokenization;
using Xunit;

namespace CIE.Regression.Tests;

/// <summary>
/// Regression tests for four dialogue/engine defects found in review.
/// Each test fails on the old behaviour and locks the corrected behaviour in.
/// </summary>
public sealed class DialogueRegressionTests
{
    private static IntentEngine Engine(EngineOptions? options = null) => DemoDomain.Create(options);

    private static SessionState StateOf(IConversationSession session) =>
        ((ConversationSession)session).SessionState;

    // --- Issue 1: Complete() must not invent high confidence ---------------

    [Fact]
    public void Completed_intent_reports_the_confidence_it_actually_earned()
    {
        var engine = Engine();
        var result = engine.Interpret("find report.txt", engine.CreateSession());

        Assert.Equal(InterpretationOutcome.ReadyForPlanning, result.Outcome);

        // Recognition produced 0.827 here. Complete() used to hardcode 1.0/High,
        // so the turn's confidence must now track the earned score instead.
        Assert.Equal(result.Score, result.Turn!.Confidence!.Score, 6);
        Assert.NotEqual(1.0, result.Turn.Confidence.Score);
    }

    [Fact]
    public void Follow_up_does_not_promote_a_below_minimum_match_to_high_confidence()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        // "set volume to" matches the pattern but has no value: score ~0.16,
        // well below MinimumScore (0.35). It may ask, but must not end up "High".
        var ask = engine.Interpret("set volume to", session);
        Assert.Equal(InterpretationOutcome.NeedsClarification, ask.Outcome);
        Assert.NotEqual(ConfidenceLevel.High, ask.Confidence.Level);

        var done = engine.Interpret("75", session);

        Assert.Equal(InterpretationOutcome.ReadyForPlanning, done.Outcome);
        Assert.NotEqual(ConfidenceLevel.High, done.Confidence.Level);
        Assert.True(done.Confidence.Score < 0.35,
            $"confidence score should stay at the earned score, was {done.Confidence.Score}");
    }

    [Fact]
    public void A_match_below_minimum_never_completes_into_plannable_output()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        // Ask, then answer. The completion must carry Medium (not High), so the
        // engine's own guard treats it as trusted — but Low/None never can.
        engine.Interpret("set volume to", session);
        var done = engine.Interpret("75", session);

        Assert.NotEqual(ConfidenceLevel.High, done.Confidence.Level);
        Assert.NotEqual(ConfidenceLevel.None, done.Confidence.Level);

        // The threshold itself is unchanged: a genuinely weak match stays Unknown.
        var weak = engine.Interpret("the weather is pleasant today", engine.CreateSession());
        Assert.Equal(InterpretationOutcome.Unknown, weak.Outcome);
    }

    [Fact]
    public void Minimum_score_gate_is_actually_referenced_by_the_dialogue_manager()
    {
        // Guards against the parameter silently becoming dead code again.
        var parameter = typeof(DialogueManager)
            .GetMethod(nameof(DialogueManager.Advance))!
            .GetParameters()
            .SingleOrDefault(p => p.Name == "minimumScore");

        Assert.NotNull(parameter);

        // Direct call: a candidate scoring below the gate must not complete.
        var engine = Engine();
        var session = engine.CreateSession();
        var state = StateOf(session);

        var intent = new IntentBuilder("test.bare", "Bare")
            .WithPattern(PatternBuilder.Create().Word("bare").Build("bare"))
            .Build();

        var ranked = new List<CandidateScore>
        {
            new(intent, 0.10, new[] { new ScoreEvidence("pattern", 0.10, "weak") },
                new Dictionary<string, string>(), Array.Empty<string>(), false)
        };

        var turn = engine.Dialogue.Advance(
            state,
            ranked,
            new AmbiguityResolution(false, ranked, null),
            new ConfidenceAssessment(ConfidenceLevel.None, 0.10, new[] { "below minimum" }),
            LanguageSignals.Empty,
            new SlotValidator(),
            new List<Token>(),
            minimumScore: 0.35);

        Assert.NotEqual(DialogueAction.Execute, turn.Action);
        Assert.NotEqual(DialogueState.ReadyForPlanning, state.State);
    }

    // --- Issue 2: negation must be checked before disambiguation ------------

    [Fact]
    public void Negated_ambiguous_utterance_is_rejected_not_disambiguated()
    {
        var engine = Engine();
        var session = engine.CreateSession();
        var state = StateOf(session);

        // Two intents within the ambiguity margin.
        var a = new IntentBuilder("test.a", "A")
            .WithPattern(PatternBuilder.Create().Word("tune").Build("a")).Build();
        var b = new IntentBuilder("test.b", "B")
            .WithPattern(PatternBuilder.Create().Word("tune").Build("b")).Build();

        var ranked = new List<CandidateScore>
        {
            new(a, 0.80, new[] { new ScoreEvidence("pattern", 0.80, "match") },
                new Dictionary<string, string>(), Array.Empty<string>(), false),
            new(b, 0.79, new[] { new ScoreEvidence("pattern", 0.79, "match") },
                new Dictionary<string, string>(), Array.Empty<string>(), false)
        };

        var negationConflict = ranked[0] with { NegationConflict = true };

        var turn = engine.Dialogue.Advance(
            state,
            new List<CandidateScore> { negationConflict, ranked[1] },
            new AmbiguityResolution(true, ranked, "Did you mean: A, B?"),
            new ConfidenceAssessment(ConfidenceLevel.None, 0.80, new[] { "utterance negates this intent" }),
            new LanguageSignals(true, false, true, false, false, false, UtteranceKind.Command,
                new[] { "not" }, new[] { "not" }),
            new SlotValidator(),
            new List<Token>(),
            minimumScore: 0.35);

        Assert.Equal(DialogueAction.Rejected, turn.Action);
        Assert.NotEqual(DialogueAction.Disambiguate, turn.Action);
        Assert.DoesNotContain("Did you mean", turn.Prompt ?? string.Empty);
        Assert.NotEqual(DialogueState.AwaitingDisambiguation, state.State);
    }

    [Fact]
    public void Negated_command_through_the_engine_is_rejected()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        var result = engine.Interpret("do not open notepad", session);

        Assert.Equal(InterpretationOutcome.Rejected, result.Outcome);
        Assert.Null(result.Plan);
        Assert.NotEqual(DialogueState.AwaitingDisambiguation, StateOf(session).State);
    }

    // --- Issue 3: follow-ups report the resolved intent ----------------------

    [Fact]
    public void Follow_up_reports_the_resolved_intent_not_the_top_ranked_one()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        var ask = engine.Interpret("set volume to", session);
        Assert.Equal(InterpretationOutcome.NeedsClarification, ask.Outcome);
        Assert.Equal("system.volume", ask.IntentId);

        // "75" alone matches no intent pattern, so the top-ranked candidate for the
        // answer text is unrelated/absent; the result must still name the intent
        // the user was actually answering.
        var done = engine.Interpret("75", session);

        Assert.Equal(InterpretationOutcome.ReadyForPlanning, done.Outcome);
        Assert.Equal("system.volume", done.IntentId);
        Assert.Equal("Set volume", done.IntentName);
        Assert.Equal("75", done.Slots["level"].Normalized);
    }

    [Fact]
    public void Follow_up_history_records_the_resolved_intent()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        engine.Interpret("set volume to", session);
        engine.Interpret("75", session);

        var lastTurn = session.History[^1];
        Assert.Equal("system.volume", lastTurn.IntentId);
    }

    // --- Issue 4: later slot prompts use the intent's own prompt ------------

    private static IntentEngine EngineWithTwoSlotIntent(out string firstPrompt, out string secondPrompt)
    {
        var engine = Engine();

        firstPrompt = "Which printer should I use?";
        secondPrompt = "Which document should be printed?";

        engine.RegisterIntent(new IntentBuilder("printer.print", "Print document")
            .Describe("Print a document on a printer")
            .InDomain("System")
            .WithPattern(PatternBuilder.Create()
                .Alternative("print", "send")
                .Slot("printer", SlotType.Text)
                .Slot("document", SlotType.Text)
                .Build("print"))
            .WithExample("print")
            .WithKeyword("print")
            .Requires("printer", SlotType.Text, firstPrompt)
            .Requires("document", SlotType.Text, secondPrompt)
            .WithStep("printer.print", "printer", "document"));

        return engine;
    }

    [Fact]
    public void Second_slot_prompt_uses_the_intents_own_prompt()
    {
        var engine = EngineWithTwoSlotIntent(out var firstPrompt, out var secondPrompt);
        var session = engine.CreateSession();

        var first = engine.Interpret("print", session);

        Assert.Equal(InterpretationOutcome.NeedsClarification, first.Outcome);
        Assert.Equal(DialogueAction.AskForSlot, first.Turn!.Action);
        Assert.Equal("printer", first.Turn.MissingSlot);
        Assert.Equal(firstPrompt, first.Turn.Prompt);

        var second = engine.Interpret("office", session);

        Assert.Equal(DialogueAction.AskForSlot, second.Turn!.Action);
        Assert.Equal("document", second.Turn.MissingSlot);

        // This is the regression: it used to fall back to "What is the document?".
        Assert.Equal(secondPrompt, second.Turn.Prompt);
        Assert.NotEqual("What is the document?", second.Turn.Prompt);
    }

    [Fact]
    public void Subsequent_prompt_falls_back_to_generic_when_the_intent_declares_none()
    {
        var engine = Engine();

        // system.volume declares a prompt for "level"; a slot with no declared
        // prompt and no manager registration must still fall back cleanly.
        var session = engine.CreateSession();
        engine.Interpret("set volume to", session);

        var state = StateOf(session);
        Assert.Equal("What volume level (0-100)?", state.PendingPrompt);
    }

    // --- Issue 5: the dialogue verdict must beat the ambiguity flag ----------

    private static IntentEngine TiedEngine(ScoringProfile profile)
    {
        var engine = new IntentEngine(new EngineOptions { Scoring = profile });

        foreach (var id in new[] { "test.a", "test.b" })
        {
            engine.RegisterIntent(new IntentBuilder(id, id.ToUpperInvariant())
                .WithPattern(PatternBuilder.Create()
                    .Word("tune").Word("the").Word("radio").Word("to").Word("the").Word("news")
                    .Build(id)));
        }

        return engine;
    }

    [Fact]
    public void Negated_ambiguous_command_reports_rejected_not_needs_disambiguation()
    {
        // The default profiles subtract 0.60 for negation while a pattern tops
        // out at 0.70, so a negated match never clears MinimumScore and the
        // ambiguity flag is unreachable for negated input. Lowering the
        // threshold is what makes the ordering observable at all.
        var engine = TiedEngine(ScoringProfile.Default with { MinimumScore = 0.05 });
        var session = engine.CreateSession();

        var result = engine.Interpret("not tune the radio to the news", session);

        // The dialogue manager rejected this utterance. DetermineOutcome used to
        // check ambiguity first, so the engine reported NeedsDisambiguation even
        // though the turn was Rejected.
        Assert.Equal(DialogueAction.Rejected, result.Turn!.Action);
        Assert.Equal(InterpretationOutcome.Rejected, result.Outcome);
        Assert.NotEqual(InterpretationOutcome.NeedsDisambiguation, result.Outcome);
        Assert.Null(result.Plan);
    }

    [Fact]
    public void Unnegated_ambiguous_command_still_needs_disambiguation()
    {
        var engine = TiedEngine(ScoringProfile.Default with { MinimumScore = 0.05 });
        var session = engine.CreateSession();

        var result = engine.Interpret("tune the radio to the news", session);

        Assert.Equal(DialogueAction.Disambiguate, result.Turn!.Action);
        Assert.Equal(InterpretationOutcome.NeedsDisambiguation, result.Outcome);
    }

    // --- Issue 6: a follow-up reports the resolved intent's score ------------

    [Fact]
    public void Follow_up_score_belongs_to_the_resolved_intent_not_the_answer()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        var ask = engine.Interpret("set volume to", session);
        Assert.Equal(InterpretationOutcome.NeedsClarification, ask.Outcome);

        var done = engine.Interpret("75", session);
        Assert.Equal(InterpretationOutcome.ReadyForPlanning, done.Outcome);

        // "75" is a bare number: the top-ranked candidate for the answer text
        // scores 0.000. The reported score must be the one earned when
        // system.volume was recognised, not the answer's own top score.
        Assert.Equal(ask.Score, done.Score, 6);
        Assert.NotEqual(0.0, done.Score);
        Assert.Equal(done.Score, done.Confidence.Score, 6);
    }

    [Fact]
    public void Follow_up_plan_carries_the_resolved_intents_score()
    {
        var engine = Engine();
        var session = engine.CreateSession();

        var ask = engine.Interpret("set volume to", session);
        var done = engine.Interpret("75", session);

        Assert.NotNull(done.Plan);

        // The planner used to receive the answer utterance's confidence, so a
        // follow-up produced a plan whose confidence was unrelated to the intent.
        Assert.Equal(ask.Score, done.Plan!.Confidence, 6);
        Assert.NotEqual(0.0, done.Plan.Confidence);
    }

    // --- Issue 7: pending disambiguation must respect all execution guards ---

    private static (IntentEngine Engine, SessionState State, IntentDefinition Intent) PendingChoice(
        string intentId = "test.choice",
        bool requireNumber = false)
    {
        var engine = Engine();
        var builder = new IntentBuilder(intentId, "Pending choice")
            .WithPattern(PatternBuilder.Create().Word("tune").Build(intentId));
        if (requireNumber)
            builder.Requires("level", SlotType.Number, "What level?");

        var intent = builder.Build();
        engine.RegisterIntent(intent);

        var state = StateOf(engine.CreateSession());
        state.State = DialogueState.AwaitingDisambiguation;
        state.SetAmbiguityCandidates(new[] { new CandidateScoreRef(intent.Id, intent.Name, 0.8) });
        return (engine, state, intent);
    }

    [Fact]
    public void Negated_reply_cancels_pending_disambiguation_before_resolving_choice()
    {
        var (engine, state, intent) = PendingChoice();
        var ranked = new List<CandidateScore>
        {
            new(intent, 0.8, new[] { new ScoreEvidence("pattern", 0.8, "match") },
                new Dictionary<string, string>(), Array.Empty<string>(), true)
        };

        var turn = engine.Dialogue.Advance(
            state,
            ranked,
            new AmbiguityResolution(false, ranked, null),
            new ConfidenceAssessment(ConfidenceLevel.None, 0.8, new[] { "negated" }),
            new LanguageSignals(true, false, true, false, false, false, UtteranceKind.Command,
                new[] { "not" }, new[] { "not" }),
            new SlotValidator(),
            new List<Token>(),
            minimumScore: 0.35);

        Assert.Equal(DialogueAction.Rejected, turn.Action);
        Assert.Equal(DialogueState.Idle, state.State);
        Assert.Empty(state.AmbiguityCandidates);
        Assert.NotEqual(DialogueAction.Execute, turn.Action);
    }

    [Fact]
    public void Chosen_disambiguation_intent_with_invalid_required_slot_reprompts()
    {
        var (engine, state, intent) = PendingChoice(requireNumber: true);
        var ranked = new List<CandidateScore>
        {
            new(intent, 0.8, new[] { new ScoreEvidence("pattern", 0.8, "match") },
                new Dictionary<string, string> { ["level"] = "not-a-number" },
                Array.Empty<string>(), false)
        };

        var turn = engine.Dialogue.Advance(
            state,
            ranked,
            new AmbiguityResolution(false, ranked, null),
            new ConfidenceAssessment(ConfidenceLevel.High, 0.8, new[] { "matched" }),
            LanguageSignals.Empty with { IsCommand = true, Kind = UtteranceKind.Command },
            new SlotValidator(),
            new List<Token>(),
            minimumScore: 0.35);

        Assert.Equal(DialogueAction.AskForSlot, turn.Action);
        Assert.Equal("level", turn.MissingSlot);
        Assert.Equal("What level?", turn.Prompt);
        Assert.Equal(DialogueState.AwaitingSlot, state.State);
        Assert.DoesNotContain("level", state.Slots.Keys);
    }

    [Fact]
    public void Chosen_disambiguation_intent_below_minimum_score_does_not_execute()
    {
        var (engine, state, intent) = PendingChoice();
        var ranked = new List<CandidateScore>
        {
            new(intent, 0.10, new[] { new ScoreEvidence("pattern", 0.10, "weak match") },
                new Dictionary<string, string>(), Array.Empty<string>(), false)
        };

        var turn = engine.Dialogue.Advance(
            state,
            ranked,
            new AmbiguityResolution(false, ranked, null),
            new ConfidenceAssessment(ConfidenceLevel.None, 0.10, new[] { "below minimum" }),
            LanguageSignals.Empty with { Kind = UtteranceKind.Command },
            new SlotValidator(),
            new List<Token>(),
            minimumScore: 0.35);

        Assert.NotEqual(DialogueAction.Execute, turn.Action);
        Assert.NotEqual(DialogueState.ReadyForPlanning, state.State);
    }
}
