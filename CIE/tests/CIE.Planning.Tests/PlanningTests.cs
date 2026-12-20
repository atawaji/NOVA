using CIE.Learning.Review;
using CIE.Contracts;
using CIE.Contracts;
using CIE.Core.Samples;
using CIE.Core.Engine;
using CIE.Core.Sessions;
using CIE.Planning.Plans;
using Xunit;

namespace CIE.Planning.Tests;

public class PlanningTests
{
    [Fact]
    public void Plan_is_ready_when_all_required_slots_are_present()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret("open notepad", engine.CreateSession());

        Assert.NotNull(result.Plan);
        Assert.Equal(PlanStatus.Ready, result.Plan!.Status);
        Assert.Equal("application.open", result.Plan.IntentId);
        Assert.Equal("application.launch", result.Plan.Steps.Single().Action);
        Assert.Equal("notepad", result.Plan.Steps.Single().Parameters["application"]);
    }

    [Fact]
    public void Plan_is_incomplete_and_lists_missing_information()
    {
        var planner = new ActionPlanner();
        var intent = new IntentBuilder("x", "X")
            .Requires("application")
            .WithStep("application.launch", "application")
            .Build();

        var plan = planner.Build(intent, new Dictionary<string, string>(), 0.5);

        Assert.Equal(PlanStatus.Incomplete, plan.Status);
        Assert.Contains("application", plan.MissingInformation);
        Assert.Null(plan.Steps.Single().Parameters["application"]);
    }

    [Fact]
    public void Plan_carries_permission_and_risk_metadata()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret("delete report.txt", engine.CreateSession());

        Assert.NotNull(result.Plan);
        var step = result.Plan!.Steps.Single();
        Assert.Equal("filesystem.write", step.Permission);
        Assert.Equal("high", step.Risk);
    }

    [Fact]
    public void Plan_serializes_to_the_documented_json_contract()
    {
        var engine = DemoDomain.Create();
        var result = engine.Interpret("open notepad", engine.CreateSession());
        var json = ActionPlanner.Serialize(result.Plan!);

        Assert.Contains("\"intent\": \"application.open\"", json);
        Assert.Contains("\"status\": \"ready\"", json);
        Assert.Contains("\"action\": \"application.launch\"", json);
        Assert.Contains("\"application\": \"notepad\"", json);
    }

    [Fact]
    public void Questions_and_negations_never_produce_plans()
    {
        var engine = DemoDomain.Create();

        foreach (var input in new[] { "can you open notepad?", "do not open notepad", "i opened notepad yesterday" })
        {
            var result = engine.Interpret(input, engine.CreateSession());
            Assert.Null(result.Plan);
        }
    }

    [Fact]
    public void Intent_without_declared_steps_gets_a_default_step()
    {
        var planner = new ActionPlanner();
        var intent = new IntentBuilder("help", "Help").Build();

        var plan = planner.Build(intent, new Dictionary<string, string>(), 0.9);

        Assert.Single(plan.Steps);
        Assert.Equal("help", plan.Steps[0].Action);
    }

    [Fact]
    public void Plan_ids_are_unique_per_build()
    {
        var engine = DemoDomain.Create();
        var session = engine.CreateSession();

        var first = engine.Interpret("open notepad", session).Plan!;
        var second = engine.Interpret("open notepad", session).Plan!;

        Assert.NotEqual(first.PlanId, second.PlanId);
    }
}

public class LearningTests
{
    [Fact]
    public void Correction_starts_as_suggested_and_does_not_match()
    {
        var store = new CIE.Learning.Review.LearningStore();
        var phrase = store.RecordCorrection("open the thing", null, "application.open");

        Assert.Equal(CIE.Contracts.LearningState.Suggested, phrase.State);
        Assert.Null(store.IntentFor("open the thing"));
    }

    [Fact]
    public void Repeated_observation_promotes_to_observed_but_not_approved()
    {
        var store = new CIE.Learning.Review.LearningStore();
        for (var i = 0; i < 4; i++) store.RecordCorrection("open the thing", null, "application.open");

        var phrase = store.AllPhrases.Single();
        Assert.Equal(CIE.Contracts.LearningState.Observed, phrase.State);
        Assert.Null(store.IntentFor("open the thing"));
    }

    [Fact]
    public void Approved_phrase_matches_exactly()
    {
        var store = new CIE.Learning.Review.LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");
        Assert.True(store.Approve("open the thing"));

        Assert.Equal("application.open", store.IntentFor("open the thing"));
        Assert.Null(store.IntentFor("open the other thing"));
    }

    [Fact]
    public void Rejected_phrase_never_matches_even_after_approval()
    {
        var store = new CIE.Learning.Review.LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");
        store.Reject("open the thing");

        Assert.Null(store.IntentFor("open the thing"));
        Assert.Equal(CIE.Contracts.LearningState.Rejected, store.AllPhrases.Single().State);
    }

    [Fact]
    public void Learning_can_be_rolled_back()
    {
        var store = new CIE.Learning.Review.LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");
        store.Approve("open the thing");

        Assert.True(store.Forget("open the thing"));
        Assert.Null(store.IntentFor("open the thing"));
        Assert.Empty(store.AllPhrases);
    }

    [Fact]
    public void Persistence_round_trips_with_schema_version()
    {
        var store = new CIE.Learning.Review.LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");
        store.Approve("open the thing");

        var json = store.ExportJson();
        Assert.Contains("\"schemaVersion\": 2", json);

        var restored = new CIE.Learning.Review.LearningStore();
        var result = restored.ImportJson(json);

        Assert.True(result.Success);
        Assert.Equal("application.open", restored.IntentFor("open the thing"));
    }

    [Fact]
    public void Future_schema_versions_are_refused()
    {
        var store = new CIE.Learning.Review.LearningStore();
        var result = store.ImportJson("{ \"schemaVersion\": 99, \"phrases\": [] }");

        Assert.False(result.Success);
        Assert.Contains("unsupported schema version", result.Error);
    }

    [Fact]
    public void Corrections_are_recorded_for_review()
    {
        var store = new CIE.Learning.Review.LearningStore();
        store.RecordCorrection("open the thing", "file.search", "application.open");

        var correction = store.Corrections.Single();
        Assert.Equal("file.search", correction.PreviousIntentId);
        Assert.Equal("application.open", correction.CorrectedIntentId);
    }
}
