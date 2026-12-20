using CIE.Core.Engine;
using CIE.Core.Samples;
using CIE.Contracts;
using CIE.Entities.Extraction;
using CIE.Entities.Validation;
using CIE.Intents.Matching;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using CIE.Vocabulary.Synonyms;
using Xunit;

namespace CIE.Intents.Tests;

public class IntentDefinitionTests
{
    [Fact]
    public void Builder_produces_a_complete_definition()
    {
        var intent = new IntentBuilder("application.open", "Open application")
            .Describe("Launch an app")
            .InDomain("Applications")
            .WithPriority(1.5)
            .WithPattern(PatternBuilder.Create().Word("open").Slot("application").Build())
            .WithExample("open notepad")
            .WithKeyword("open")
            .Requires("application")
            .OptionalSlot("profile")
            .WithStep("application.launch", "application")
            .WithMetadata("risk", "low")
            .Build();

        Assert.Equal("application.open", intent.Id);
        Assert.Equal("Applications", intent.Domain);
        Assert.Equal(1.5, intent.Priority);
        Assert.Single(intent.Patterns);
        Assert.Single(intent.RequiredSlots);
        Assert.Single(intent.Slots.Where(s => !s.Required));
        Assert.Equal("low", intent.Metadata["risk"]);
    }

    [Fact]
    public void Requires_is_idempotent()
    {
        var intent = new IntentBuilder("x", "X").Requires("a").Requires("a").Requires("A").Build();
        Assert.Single(intent.RequiredSlots);
    }

    [Fact]
    public void Duplicate_intent_registration_throws()
    {
        var engine = new IntentEngine();
        engine.RegisterIntent(new IntentBuilder("x", "X").Build());

        Assert.Throws<InvalidOperationException>(() =>
            engine.RegisterIntent(new IntentBuilder("x", "X").Build()));
    }

    [Fact]
    public void Disabled_intents_are_ignored()
    {
        var engine = new IntentEngine();
        engine.RegisterIntent(new IntentBuilder("x", "X")
            .WithPattern(PatternBuilder.Create().Word("hello").Build())
            .Disable()
            .Build());

        var result = engine.Interpret("hello", engine.CreateSession());
        Assert.Null(result.IntentId);
    }

    [Fact]
    public void Intents_collection_is_a_snapshot_not_live_state()
    {
        var engine = new IntentEngine();
        engine.RegisterIntent(new IntentBuilder("x", "X").Build());

        var snapshot = engine.Intents;
        engine.RegisterIntent(new IntentBuilder("y", "Y").Build());

        Assert.Single(snapshot);
        Assert.Equal(2, engine.Intents.Count);
    }
}

public class PatternMatcherTests
{
    private static (PatternMatcher Matcher, SynonymDictionary Synonyms) Create()
    {
        var synonyms = new SynonymDictionary();
        synonyms.Add(new SynonymMapping("open", new[] { "launch", "start" }, SynonymDirection.Bidirectional, VocabularyDomain.Applications));
        return (new PatternMatcher(synonyms), synonyms);
    }

    private static (NormalizedText Text, IReadOnlyList<Token> Tokens, IReadOnlyList<EntityMatch> Entities) Parse(string input)
    {
        var normalizer = new TextNormalizer();
        var tokenizer = new Tokenizer();
        var text = normalizer.Normalize(input);
        var tokens = tokenizer.Tokenize(text);
        return (text, tokens, new EntityExtractor().Extract(text, tokens));
    }

    [Fact]
    public void Exact_phrase_matches()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("open notepad");
        var pattern = PatternBuilder.Create().Word("open").Slot("application").Build();

        var match = matcher.Match(pattern, tokens, entities);
        Assert.NotNull(match);
        Assert.Equal("notepad", match!.Slots["application"]);
    }

    [Fact]
    public void Synonyms_expand_alternatives()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("launch notepad");
        var pattern = PatternBuilder.Create().Alternative("open").Slot("application").Build();

        Assert.NotNull(matcher.Match(pattern, tokens, entities));
    }

    [Fact]
    public void Filler_words_may_be_skipped_between_parts()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("open the notepad");
        var pattern = PatternBuilder.Create().Word("open").Slot("application").Build();

        var match = matcher.Match(pattern, tokens, entities);
        Assert.NotNull(match);
        Assert.Equal("notepad", match!.Slots["application"]);
    }

    [Fact]
    public void Optional_parts_may_be_absent()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("open notepad");
        var pattern = PatternBuilder.Create().Optional("please").Word("open").Slot("application").Build();

        Assert.NotNull(matcher.Match(pattern, tokens, entities));
    }

    [Fact]
    public void Unrelated_words_do_not_match()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("the weather is nice");
        var pattern = PatternBuilder.Create().Alternative("open").Slot("application").Build();

        Assert.Null(matcher.Match(pattern, tokens, entities));
    }

    [Fact]
    public void Patterns_are_predictable_not_bag_of_words()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("notepad open the window");
        var pattern = PatternBuilder.Create().Word("open").Slot("application").Build();

        // Order matters: this must NOT match just because both words appear.
        Assert.Null(matcher.Match(pattern, tokens, entities));
    }

    [Fact]
    public void Guard_can_reject_a_match()
    {
        var (matcher, _) = Create();
        var (_, tokens, entities) = Parse("open notepad");
        var pattern = new IntentPattern("p", new[] { PatternPart.Word("open"), PatternPart.Slot("application") },
            Guard: _ => false);

        Assert.Null(matcher.Match(pattern, tokens, entities));
    }
}

public class ConfigurationTests
{
    [Fact]
    public void Engine_options_are_honoured()
    {
        var options = new EngineOptions { MinimumScore = 0.9, MaxCandidates = 2 };
        var engine = new IntentEngine(options);

        Assert.Equal(0.9, engine.Options.MinimumScore);
        Assert.Equal(2, engine.Options.MaxCandidates);
    }

    [Fact]
    public void Custom_entity_types_can_be_registered()
    {
        var engine = new IntentEngine();
        engine.RegisterEntityType(EntityTypeDefinition.Create("ticket", @"\b[A-Z]{2}-\d{4}\b"));

        Assert.Contains(engine.EntityTypes, t => t.Name == "ticket");
    }

    [Fact]
    public void Vocabulary_can_be_loaded_from_json()
    {
        var engine = new IntentEngine();
        engine.LoadVocabulary("""
        {
          "version": 1,
          "groups": [
            { "canonical": "open", "alternatives": ["launch"], "direction": "bidirectional", "domain": "Applications" }
          ]
        }
        """);

        Assert.Contains("launch", engine.Synonyms.Variants("open"));
    }

    [Fact]
    public void Diagnostics_track_interpretations()
    {
        var engine = DemoDomain.Create();
        engine.Interpret("open notepad", engine.CreateSession());
        engine.Interpret("do not open notepad", engine.CreateSession());

        var diagnostics = engine.Diagnostics;
        Assert.Equal(2, diagnostics.Interpretations);
        Assert.Equal(1, diagnostics.Rejected);
        Assert.NotEmpty(diagnostics.Recent);
    }
}
