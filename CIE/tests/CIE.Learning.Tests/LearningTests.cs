using CIE.Contracts;
using CIE.Learning.Review;
using Xunit;

namespace CIE.Learning.Tests;

/// <summary>
/// Learning is review-gated: a correction is only evidence after it has been
/// observed repeatedly, and only approved phrases influence recognition.
/// </summary>
public sealed class LearningTests
{
    [Fact]
    public void Correction_starts_as_suggested()
    {
        var store = new LearningStore();

        var phrase = store.RecordCorrection("open the thing", null, "application.open");

        Assert.Equal(LearningState.Suggested, phrase.State);
        Assert.Null(store.IntentFor("open the thing"));
        Assert.Empty(store.ApprovedPhrases);
    }

    [Fact]
    public void Repeated_observation_promotes_to_observed_not_approved()
    {
        var store = new LearningStore();

        for (var i = 0; i < 3; i++)
            store.RecordCorrection("open the thing", null, "application.open");

        var phrase = store.AllPhrases.Single(p => p.Phrase == "open the thing");

        Assert.Equal(LearningState.Observed, phrase.State);
        Assert.Null(store.IntentFor("open the thing"));
    }

    [Fact]
    public void Approval_is_required_before_a_phrase_is_used()
    {
        var store = new LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");

        var approved = store.Approve("open the thing");

        Assert.True(approved);
        Assert.Equal("application.open", store.IntentFor("open the thing"));
        Assert.Single(store.ApprovedPhrases);
    }

    [Fact]
    public void Approving_an_unknown_phrase_fails()
    {
        var store = new LearningStore();

        Assert.False(store.Approve("never seen this"));
    }

    [Fact]
    public void Rejected_phrases_never_match()
    {
        var store = new LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");
        store.Approve("open the thing");

        Assert.True(store.Reject("open the thing"));
        Assert.Null(store.IntentFor("open the thing"));
    }

    [Fact]
    public void Forget_removes_the_phrase_entirely()
    {
        var store = new LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");

        Assert.True(store.Forget("open the thing"));
        Assert.Empty(store.AllPhrases);
    }

    [Fact]
    public void Approved_phrases_survive_a_save_and_load_round_trip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cie-learn-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LearningStore();
            store.RecordCorrection("open the thing", null, "application.open");
            store.Approve("open the thing");
            store.SaveTo(path);

            var reloaded = new LearningStore();
            var result = reloaded.LoadFrom(path);

            Assert.True(result.Success);
            Assert.Equal("application.open", reloaded.IntentFor("open the thing"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Loading_a_missing_file_reports_failure_without_throwing()
    {
        var store = new LearningStore();

        var result = store.LoadFrom(Path.Combine(Path.GetTempPath(), $"absent-{Guid.NewGuid():N}.json"));

        Assert.False(result.Success);
        Assert.Empty(store.AllPhrases);
    }

    [Fact]
    public void Corrupt_storage_does_not_throw()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cie-corrupt-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ not json at all");

            var store = new LearningStore();
            var result = store.LoadFrom(path);

            Assert.False(result.Success);
            Assert.NotNull(result.Error);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Export_then_import_preserves_approved_phrases()
    {
        var store = new LearningStore();
        store.RecordCorrection("open the thing", null, "application.open");
        store.Approve("open the thing");

        var json = store.ExportJson();
        var other = new LearningStore();
        var result = other.ImportJson(json);

        Assert.True(result.Success);
        Assert.Equal("application.open", other.IntentFor("open the thing"));
    }
}
