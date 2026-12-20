using CIE.Contracts;
using CIE.Storage.Json;
using Xunit;

namespace CIE.Storage.Tests;

/// <summary>
/// The JSON repository owns the on-disk format. These tests pin the document
/// shape and the failure modes, because a silent format change would corrupt
/// users' learning files.
/// </summary>
public sealed class JsonLearningRepositoryTests
{
    private readonly JsonLearningRepository _repository = new();

    private static LearningSnapshot Sample() => new(
        JsonLearningRepository.CurrentSchemaVersion,
        new[]
        {
            new LearnedPhrase("open the thing", "application.open", LearningState.Approved,
                3, 1.0, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new LearnedPhrase("launch mail", "application.open", LearningState.Suggested,
                1, 0.3, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)
        },
        new[]
        {
            new CorrectionRecord(DateTimeOffset.UnixEpoch, "open the thing",
                null, "application.open", LearningState.Suggested)
        });

    [Fact]
    public void Format_is_json()
    {
        Assert.Equal("json", _repository.Format);
    }

    [Fact]
    public void Round_trip_preserves_phrases_and_corrections()
    {
        var document = _repository.Serialize(Sample());

        var loaded = _repository.Deserialize(document);

        Assert.True(loaded.Success);
        Assert.NotNull(loaded.Snapshot);
        Assert.Equal(2, loaded.Snapshot!.Phrases.Count);
        Assert.Equal(1, loaded.Snapshot.Corrections.Count);

        var approved = loaded.Snapshot.Phrases.Single(p => p.State == LearningState.Approved);
        Assert.Equal("open the thing", approved.Phrase);
        Assert.Equal("application.open", approved.IntentId);
        Assert.Equal(3, approved.Observations);
    }

    [Fact]
    public void Document_uses_the_documented_field_names()
    {
        var document = _repository.Serialize(Sample());

        Assert.Contains("\"schemaVersion\"", document);
        Assert.Contains("\"phrases\"", document);
        Assert.Contains("\"corrections\"", document);
        Assert.Contains("\"intent\"", document);
        Assert.Contains("\"observations\"", document);
    }

    [Fact]
    public void Unknown_schema_version_is_rejected()
    {
        var loaded = _repository.Deserialize("{ \"schemaVersion\": 99, \"phrases\": [] }");

        Assert.False(loaded.Success);
        Assert.Contains("unsupported schema version", loaded.Error);
    }

    [Fact]
    public void Invalid_json_is_reported_not_thrown()
    {
        var loaded = _repository.Deserialize("{ not json ");

        Assert.False(loaded.Success);
        Assert.Contains("invalid json", loaded.Error);
    }

    [Fact]
    public void Empty_document_is_rejected()
    {
        Assert.False(_repository.Deserialize("").Success);
        Assert.False(_repository.Deserialize("   ").Success);
    }

    [Fact]
    public void Missing_file_is_reported()
    {
        var path = Path.Combine(Path.GetTempPath(), $"absent-{Guid.NewGuid():N}.json");

        var loaded = _repository.Load(path);

        Assert.False(loaded.Success);
        Assert.Equal("file not found", loaded.Error);
    }

    [Fact]
    public void Save_then_load_round_trips_through_disk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cie-{Guid.NewGuid():N}.json");
        try
        {
            _repository.Save(Sample(), path);
            var loaded = _repository.Load(path);

            Assert.True(loaded.Success);
            Assert.Equal(2, loaded.Snapshot!.Phrases.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Save_creates_missing_directories()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"cie-{Guid.NewGuid():N}", "nested");
        var path = Path.Combine(directory, "learning.json");
        try
        {
            _repository.Save(Sample(), path);

            Assert.True(File.Exists(path));
        }
        finally
        {
            var root = Directory.GetParent(directory);
            if (root is not null && root.Exists) root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Save_does_not_leave_a_temporary_file_behind()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cie-{Guid.NewGuid():N}.json");
        try
        {
            _repository.Save(Sample(), path);

            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
