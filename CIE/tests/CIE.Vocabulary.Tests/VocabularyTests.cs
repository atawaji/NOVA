using CIE.Contracts;
using CIE.Vocabulary.Synonyms;
using Xunit;

namespace CIE.Vocabulary.Tests;

public class VocabularyTests
{
    private static SynonymDictionary Dictionary() => new();

    [Fact]
    public void Bidirectional_group_makes_all_members_interchangeable()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("open", new[] { "launch", "start" }, SynonymDirection.Bidirectional, VocabularyDomain.Applications));

        Assert.Contains("launch", dict.Variants("open"));
        Assert.Contains("open", dict.Variants("launch"));
        Assert.True(dict.AreSynonyms("start", "open"));
    }

    [Fact]
    public void One_way_mapping_does_not_leak_backwards()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("search", new[] { "find" }, SynonymDirection.OneWay, VocabularyDomain.Files));

        Assert.Contains("find", dict.Variants("search"));
        Assert.DoesNotContain("search", dict.Variants("find"));
    }

    [Fact]
    public void Multi_word_synonyms_are_supported()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("flight", new[] { "plane ticket", "airfare" }, SynonymDirection.Bidirectional, VocabularyDomain.General));

        Assert.Contains("plane ticket", dict.Variants("flight"));
        Assert.Equal("flight", dict.Canonical("plane ticket"));
    }

    [Fact]
    public void Disabled_mappings_stop_expanding()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("open", new[] { "launch" }, SynonymDirection.Bidirectional, VocabularyDomain.Applications));

        Assert.True(dict.Enable("open", false));
        Assert.DoesNotContain("launch", dict.Variants("open"));
    }

    [Fact]
    public void Conflicts_are_detected_instead_of_silently_overriding()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("open", new[] { "launch" }, SynonymDirection.Bidirectional, VocabularyDomain.Applications));

        var report = dict.Add(new SynonymMapping("launch", new[] { "fire" }, SynonymDirection.Bidirectional, VocabularyDomain.Computer));

        Assert.NotEmpty(report.Conflicts);
        Assert.Equal(0, report.GroupsAdded);
    }

    [Fact]
    public void Domains_are_recorded_per_mapping()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("delete", new[] { "remove" }, SynonymDirection.Bidirectional, VocabularyDomain.Files));

        var mapping = dict.Mappings.Single(m => m.Canonical == "delete");
        Assert.Equal(VocabularyDomain.Files, mapping.Domain);
    }

    [Fact]
    public void Export_and_import_round_trip()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("open", new[] { "launch", "start" }, SynonymDirection.Bidirectional, VocabularyDomain.Applications));

        var json = dict.ExportJson();
        var restored = Dictionary();
        var report = restored.ImportJson(json);

        Assert.Equal(1, report.GroupsAdded);
        Assert.Contains("launch", restored.Variants("open"));
    }

    [Fact]
    public void Invalid_json_is_reported_not_thrown()
    {
        var report = Dictionary().ImportJson("{ not json");
        Assert.NotEmpty(report.Warnings);
    }

    [Fact]
    public void Duplicate_alternatives_are_deduplicated()
    {
        var dict = Dictionary();
        dict.Add(new SynonymMapping("open", new[] { "launch", "launch", "LAUNCH" }, SynonymDirection.Bidirectional, VocabularyDomain.Applications));

        Assert.Single(dict.Mappings.Single(m => m.Canonical == "open").Alternatives);
    }
}
