using CIE.Core.Samples;
using NOVA.Contracts.Language;
using NOVA.Contracts.Learning;
using NOVA.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>
/// Contract tests for the review-gated learning bridge in the language adapter.
/// Only approved phrases may influence recognition, and even then only as a
/// declarative intent hint that builds plans through the normal planner.
/// </summary>
public sealed class LearningVocabularyTests
{
    private static CieLanguageService NewService() => new(DemoDomain.Create());

    [Fact]
    public void Suggested_phrase_does_not_affect_recognition_until_explicitly_approved()
    {
        var service = NewService();
        var session = service.CreateSession();

        var baseline = service.Interpret(session, "print my grocery list");
        Assert.Equal(LanguageOutcome.Unknown, baseline.Outcome);
        Assert.Null(baseline.ProposedPlan);

        var recorded = service.RecordCorrection("  Print   My Grocery List ", null, "system.shutdown");
        Assert.Equal("print my grocery list", recorded.Phrase);
        Assert.Equal("system.shutdown", recorded.IntentId);
        Assert.Equal(VocabularyLearningState.Suggested, recorded.State);
        Assert.Equal(1, recorded.Observations);
        Assert.Null(service.IntentFor("print my grocery list"));

        var stillUnknown = service.Interpret(session, "print my grocery list");
        Assert.Equal(LanguageOutcome.Unknown, stillUnknown.Outcome);
        Assert.Null(stillUnknown.ProposedPlan);

        Assert.True(service.Approve("print my grocery list"));
        Assert.Equal("system.shutdown", service.IntentFor("PRINT MY GROCERY LIST"));

        var learned = service.Interpret(session, "print my grocery list");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, learned.Outcome);
        Assert.Equal("system.shutdown", learned.IntentId);
        Assert.Equal("Shut down computer", learned.IntentName);
        Assert.Equal(DialogueMove.Execute, learned.Move);
        Assert.Equal(ConfidenceLevel.Medium, learned.Confidence.Level);
        Assert.Contains("approved learned phrase maps the input to 'system.shutdown'", learned.Explanation, StringComparison.Ordinal);
        var candidate = Assert.Single(learned.Candidates);
        Assert.Equal("approvedLearning", Assert.Single(candidate.Evidence).Source);
        var plan = Assert.IsType<PlanProposal>(learned.ProposedPlan);
        Assert.Equal("system.shutdown", plan.IntentId);
        var step = Assert.Single(plan.Steps);
        Assert.Equal("system.shutdown", step.CapabilityId);
        Assert.Empty(step.Parameters);
        Assert.Equal("system.power", step.Permission);
        Assert.Equal("critical", step.Risk);
    }

    [Fact]
    public void Approved_phrase_for_intent_with_required_slots_stays_text_only_and_asks_for_detail()
    {
        var service = NewService();
        var session = service.CreateSession();

        service.RecordCorrection("show me the sky", null, "application.open");
        Assert.True(service.Approve("show me the sky"));

        var learned = service.Interpret(session, "show me the sky");

        Assert.Equal(LanguageOutcome.Recognized, learned.Outcome);
        Assert.Equal("application.open", learned.IntentId);
        Assert.Null(learned.ProposedPlan);
        Assert.Equal(DialogueMove.Clarify, learned.Move);
        Assert.NotNull(learned.Prompt);
        Assert.Contains("Which application should I open?", learned.Prompt!.Text, StringComparison.Ordinal);
        Assert.Equal("application", learned.Prompt.SlotName);
        var candidate = Assert.Single(learned.Candidates);
        Assert.Contains("application", candidate.MissingSlots);
        Assert.Contains("approved learned phrase maps the input", learned.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Approved_phrase_never_overrides_an_existing_interpretation()
    {
        var service = NewService();
        var session = service.CreateSession();

        service.RecordCorrection("open notepad", null, "system.shutdown");
        Assert.True(service.Approve("open notepad"));

        var envelope = service.Interpret(session, "open notepad");

        Assert.Equal(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
        Assert.Equal("application.open", envelope.IntentId);
        var plan = Assert.IsType<PlanProposal>(envelope.ProposedPlan);
        var step = Assert.Single(plan.Steps);
        Assert.Equal("application.launch", step.CapabilityId);
        Assert.Equal("notepad", step.Parameters["application"]);
    }

    [Theory]
    [InlineData("do not open notepad", LanguageOutcome.Rejected)]
    [InlineData("what is the weather", LanguageOutcome.Unknown)]
    [InlineData("I printed my grocery list earlier", LanguageOutcome.Unknown)]
    [InlineData("if you print my grocery list then wait", LanguageOutcome.Unknown)]
    public void Approved_phrase_never_bypasses_question_negation_tense_or_conditional_checks(
        string phrase,
        LanguageOutcome expectedOutcome)
    {
        var service = NewService();
        var session = service.CreateSession();

        service.RecordCorrection(phrase, null, "system.shutdown");
        Assert.True(service.Approve(phrase));
        Assert.Equal("system.shutdown", service.IntentFor(phrase));

        var envelope = service.Interpret(session, phrase);

        Assert.Equal(expectedOutcome, envelope.Outcome);
        Assert.Null(envelope.ProposedPlan);
    }

    [Fact]
    public void Rejected_and_forgotten_phrases_never_affect_recognition()
    {
        var service = NewService();
        var session = service.CreateSession();
        const string phrase = "print my grocery list";

        service.RecordCorrection(phrase, null, "system.shutdown");
        Assert.True(service.Approve(phrase));
        Assert.NotNull(service.Interpret(session, phrase).ProposedPlan);

        Assert.True(service.Reject(phrase));
        Assert.Null(service.IntentFor(phrase));
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, phrase).Outcome);

        // Repeated corrections of a rejected phrase keep it rejected; they cannot
        // accumulate observations into approval.
        service.RecordCorrection(phrase, null, "system.shutdown");
        service.RecordCorrection(phrase, null, "system.shutdown");
        service.RecordCorrection(phrase, null, "system.shutdown");
        var rejected = Assert.Single(service.GetSnapshot().Phrases);
        Assert.Equal(VocabularyLearningState.Rejected, rejected.State);
        Assert.Null(service.IntentFor(phrase));
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, phrase).Outcome);

        Assert.True(service.Approve(phrase));
        Assert.NotNull(service.IntentFor(phrase));

        Assert.True(service.Forget(phrase));
        Assert.False(service.Forget(phrase));
        Assert.Empty(service.GetSnapshot().Phrases);
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, phrase).Outcome);
    }

    [Fact]
    public void Repeated_observations_promote_to_observed_but_never_auto_approve()
    {
        var service = NewService();
        var session = service.CreateSession();
        const string phrase = "print my grocery list";

        service.RecordCorrection(phrase, null, "system.shutdown");
        service.RecordCorrection(phrase, null, "system.shutdown");
        var third = service.RecordCorrection(phrase, null, "system.shutdown");

        Assert.Equal(VocabularyLearningState.Observed, third.State);
        Assert.Equal(3, third.Observations);
        Assert.Null(service.IntentFor(phrase));
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, phrase).Outcome);

        Assert.True(service.Approve(phrase));
        Assert.Equal("system.shutdown", service.IntentFor(phrase));
        Assert.NotNull(service.Interpret(session, phrase).ProposedPlan);
    }

    [Fact]
    public void Replacing_an_approved_mapping_requires_forgetting_then_new_approval()
    {
        var service = NewService();
        var session = service.CreateSession();
        const string phrase = "print my grocery list";

        service.RecordCorrection(phrase, null, "system.shutdown");
        Assert.True(service.Approve(phrase));
        Assert.Equal("system.shutdown", service.Interpret(session, phrase).IntentId);

        Assert.True(service.Forget(phrase));
        var changed = service.RecordCorrection(phrase, null, "help");

        Assert.Equal(VocabularyLearningState.Suggested, changed.State);
        Assert.Equal(1, changed.Observations);
        Assert.Equal("help", changed.IntentId);
        Assert.Null(service.IntentFor(phrase));
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, phrase).Outcome);

        Assert.True(service.Approve(phrase));
        Assert.Equal("help", service.IntentFor(phrase));
        var learned = service.Interpret(session, phrase);
        Assert.Equal("help", learned.IntentId);
        Assert.NotNull(learned.ProposedPlan);
        Assert.Equal("help", learned.ProposedPlan!.IntentId);
    }

    [Fact]
    public void Phrase_content_stays_literal_data_and_is_never_embedded_in_plans()
    {
        var service = NewService();
        var session = service.CreateSession();
        const string injection = "print my list; Remove-Item -Recurse C:\\ ; <script>alert(1)</script>";
        const string intentId = "system.shutdown";

        service.RecordCorrection(injection, null, intentId);
        Assert.True(service.Approve(injection));

        var learned = service.Interpret(session, injection);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, learned.Outcome);
        Assert.Equal(intentId, learned.IntentId);
        var plan = Assert.IsType<PlanProposal>(learned.ProposedPlan);
        var serialized = string.Join("|", plan.Steps.Select(step =>
            $"{step.CapabilityId}:{string.Join(",", step.Parameters.Select(pair => $"{pair.Key}={pair.Value}"))}"));
        Assert.DoesNotContain("Remove-Item", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("script", serialized, StringComparison.OrdinalIgnoreCase);

        // The phrase is an exact hint only; it does not make unrelated utterances match.
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, "print something else").Outcome);
        Assert.Contains(service.GetSnapshot().Corrections, correction =>
            correction.CorrectedIntentId == intentId && correction.Input == injection);
    }

    [Fact]
    public void Adapter_maps_snapshot_and_imports_only_known_intents()
    {
        var service = NewService();
        Assert.Contains(service.KnownIntents, intent => intent.Id == "system.shutdown" && intent.Name == "Shut down computer");
        Assert.True(service.IsKnownIntent("APPLICATION.OPEN"));
        Assert.False(service.IsKnownIntent("not.a.known.intent"));

        service.RecordCorrection("print my grocery list", null, "system.shutdown");
        Assert.True(service.Approve("print my grocery list"));
        var snapshot = service.GetSnapshot();
        Assert.Equal(VocabularySnapshot.CurrentSchemaVersion, snapshot.SchemaVersion);
        var entry = Assert.Single(snapshot.Phrases);
        Assert.Equal("print my grocery list", entry.Phrase);
        Assert.Equal("system.shutdown", entry.IntentId);
        Assert.Equal(VocabularyLearningState.Approved, entry.State);

        var imported = service.ImportSnapshot(new VocabularySnapshot(
            VocabularySnapshot.CurrentSchemaVersion,
            [
                entry,
                new VocabularyEntry(
                    "stale phrase",
                    "not.a.known.intent",
                    VocabularyLearningState.Approved,
                    1,
                    1.0,
                    entry.FirstSeen,
                    entry.LastSeen)
            ],
            Array.Empty<VocabularyCorrection>()));
        var kept = Assert.Single(imported.Phrases);
        Assert.Equal("print my grocery list", kept.Phrase);
        Assert.Null(service.IntentFor("stale phrase"));

        // Re-import replaces prior phrases rather than merging stale approvals.
        var cleared = service.ImportSnapshot(VocabularySnapshot.Empty);
        Assert.Empty(cleared.Phrases);
        Assert.Null(service.IntentFor("print my grocery list"));
    }
}
