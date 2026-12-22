using CIE.Core.Samples;
using NOVA.Contracts.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>
/// Deterministic ambiguity exercised through the real vendored engine: two
/// configured intents tie on the same utterance, the session asks the user to
/// choose, and the follow-up resolves only inside that session.
/// </summary>
public sealed class DisambiguationFlowTests
{
    private const string AmbiguousConfiguration = """
        {
          "intents": [
            {
              "id": "demo.first",
              "name": "Tune first",
              "patterns": ["tune radio", "alpha"],
              "examples": ["tune radio"],
              "steps": [
                { "action": "demo.first.run", "permission": "demo.first", "risk": "low" }
              ]
            },
            {
              "id": "demo.second",
              "name": "Tune second",
              "patterns": ["tune radio", "beta"],
              "examples": ["tune radio"],
              "steps": [
                { "action": "demo.second.run", "permission": "demo.second", "risk": "low" }
              ]
            }
          ]
        }
        """;

    private static CieLanguageService NewServiceWithAmbiguity()
    {
        var service = new CieLanguageService(DemoDomain.Create());
        var load = service.LoadIntentConfiguration(AmbiguousConfiguration);
        Assert.True(load.Success, string.Join("; ", load.Issues.Select(issue => issue.Message)));
        return service;
    }

    [Fact]
    public void Tied_utterance_asks_for_disambiguation_without_a_plan()
    {
        var service = NewServiceWithAmbiguity();
        var session = service.CreateSession();

        var envelope = service.Interpret(session, "tune radio");

        Assert.Equal(LanguageOutcome.NeedsDisambiguation, envelope.Outcome);
        Assert.Equal(DialogueMove.Disambiguate, envelope.Move);
        Assert.Null(envelope.ProposedPlan);
        Assert.True(session.HasPendingQuestion);
        var prompt = Assert.IsType<DialoguePrompt>(envelope.Prompt);
        Assert.Contains("Did you mean", prompt.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            ["demo.first", "demo.second"],
            prompt.Options.Select(option => option.IntentId).OrderBy(id => id, StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["Tune first", "Tune second"],
            prompt.Options.Select(option => option.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Follow_up_choice_resolves_the_pending_disambiguation_in_the_same_session()
    {
        var service = NewServiceWithAmbiguity();
        var session = service.CreateSession();

        var ambiguous = service.Interpret(session, "tune radio");
        Assert.Equal(LanguageOutcome.NeedsDisambiguation, ambiguous.Outcome);

        var chosen = service.Interpret(session, "alpha");

        Assert.Equal(LanguageOutcome.ReadyForPlanning, chosen.Outcome);
        Assert.Equal("demo.first", chosen.IntentId);
        Assert.False(session.HasPendingQuestion);
        var plan = Assert.IsType<PlanProposal>(chosen.ProposedPlan);
        var step = Assert.Single(plan.Steps);
        Assert.Equal("demo.first.run", step.CapabilityId);
    }

    [Fact]
    public void Pending_disambiguation_is_isolated_to_its_own_session()
    {
        var service = NewServiceWithAmbiguity();
        var first = service.CreateSession();
        var second = service.CreateSession();

        var ambiguous = service.Interpret(first, "tune radio");
        Assert.Equal(LanguageOutcome.NeedsDisambiguation, ambiguous.Outcome);

        // A separate session has no pending choice, so the same follow-up word
        // is interpreted fresh rather than resolving the first session's prompt.
        var fresh = service.Interpret(second, "alpha");
        Assert.Equal("demo.first", fresh.IntentId);
        Assert.True(first.HasPendingQuestion);

        var resolved = service.Interpret(first, "alpha");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, resolved.Outcome);
        Assert.Equal("demo.first", resolved.IntentId);
        Assert.False(first.HasPendingQuestion);
    }

    [Fact]
    public void Negated_reply_cancels_pending_disambiguation_without_a_plan()
    {
        var service = NewServiceWithAmbiguity();
        var session = service.CreateSession();
        Assert.Equal(LanguageOutcome.NeedsDisambiguation, service.Interpret(session, "tune radio").Outcome);

        var rejected = service.Interpret(session, "do not tune radio");

        Assert.Equal(LanguageOutcome.Rejected, rejected.Outcome);
        Assert.Equal(DialogueMove.Rejected, rejected.Move);
        Assert.Null(rejected.ProposedPlan);
        Assert.False(session.HasPendingQuestion);
    }
}
