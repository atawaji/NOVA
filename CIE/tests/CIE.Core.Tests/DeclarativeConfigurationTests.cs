using CIE.Contracts;
using CIE.Core.Configuration;
using CIE.Core.Engine;
using CIE.Core.Sessions;
using Xunit;

namespace CIE.Core.Tests;

public class DeclarativeConfigurationTests
{
    private const string Valid = """
    {
      "schemaVersion": 1,
      "vocabulary": [
        { "canonical": "open", "alternatives": ["launch"], "direction": "bidirectional", "domain": "Applications" }
      ],
      "intents": [
        {
          "id": "application.open",
          "name": "Open application",
          "patterns": ["[please] (open|launch) {application:Application}"],
          "examples": ["open notepad"],
          "keywords": ["open"],
          "slots": [{ "name": "application", "type": "Application", "required": true, "prompt": "Which application?" }],
          "steps": [{ "action": "application.launch", "inputs": ["application"], "risk": "low" }]
        }
      ]
    }
    """;

    [Fact]
    public void Valid_configuration_loads_without_recompiling()
    {
        var result = ConfigurationLoader.Load(Valid);

        Assert.True(result.Success);
        Assert.Single(result.Intents);
        Assert.Single(result.Vocabulary);
        Assert.Equal("application.open", result.Intents[0].Id);
    }

    [Fact]
    public void Loaded_configuration_drives_real_recognition()
    {
        var engine = new IntentEngine();
        var load = engine.LoadConfiguration(Valid);
        Assert.True(load.Success);

        var result = engine.Interpret("open notepad", engine.CreateSession());

        Assert.Equal("application.open", result.IntentId);
        Assert.Equal(Contracts.InterpretationOutcome.ReadyForPlanning, result.Outcome);
        Assert.Equal("notepad", result.Slots["application"].Normalized);
    }

    [Fact]
    public void Loaded_vocabulary_expands_synonyms()
    {
        var engine = new IntentEngine();
        engine.LoadConfiguration(Valid);

        var result = engine.Interpret("launch notepad", engine.CreateSession());
        Assert.Equal("application.open", result.IntentId);
    }

    [Fact]
    public void Loaded_slot_prompt_is_used_by_dialogue()
    {
        var engine = new IntentEngine();
        engine.LoadConfiguration(Valid);

        var result = engine.Interpret("open an application", engine.CreateSession());
        Assert.Equal("Which application?", result.Turn!.Prompt);
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        var json = """
        {
          "intents": [
            { "id": "x", "patterns": ["hello"] },
            { "id": "x", "patterns": ["hi"] }
          ]
        }
        """;

        var result = ConfigurationLoader.Load(json);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("duplicate id"));
    }

    [Fact]
    public void Missing_id_is_rejected()
    {
        var result = ConfigurationLoader.Load("""{ "intents": [ { "patterns": ["hello"] } ] }""");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("missing id"));
    }

    [Fact]
    public void Unparsable_pattern_is_reported()
    {
        var result = ConfigurationLoader.Load("""{ "intents": [ { "id": "x", "patterns": ["(unclosed"] } ] }""");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("unparsable pattern"));
    }

    [Fact]
    public void Unknown_slot_type_warns_and_falls_back_to_text()
    {
        var result = ConfigurationLoader.Load("""
        { "intents": [ { "id": "x", "patterns": ["hello"], "slots": [{ "name": "s", "type": "Nonsense" }] } ] }
        """);

        Assert.True(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Severity == "warning" && d.Message.Contains("unknown slot type"));
        Assert.Equal(SlotType.Text, result.Intents[0].Slot("s")!.Type);
    }

    [Fact]
    public void Future_schema_version_is_rejected()
    {
        var result = ConfigurationLoader.Load("""{ "schemaVersion": 9, "intents": [] }""");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("unsupported schema version"));
    }

    [Fact]
    public void Invalid_json_is_reported_not_thrown()
    {
        var result = ConfigurationLoader.Load("{ not json");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("invalid JSON"));
    }

    [Fact]
    public void Intent_without_any_trigger_warns()
    {
        var result = ConfigurationLoader.Load("""{ "intents": [ { "id": "x" } ] }""");

        Assert.True(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("can never match"));
    }

    [Fact]
    public void Pattern_parser_handles_optionals_alternatives_and_slots()
    {
        var pattern = PatternParser.Parse("[please] (open|launch) {application:Application}", "p");

        Assert.NotNull(pattern);
        Assert.Equal(PatternPartKind.Optional, pattern!.Parts[0].Kind);
        Assert.Equal(PatternPartKind.Alternative, pattern.Parts[1].Kind);
        Assert.Equal(PatternPartKind.Slot, pattern.Parts[2].Kind);
        Assert.Equal(SlotType.Application, pattern.Parts[2].SlotType);
    }

    [Fact]
    public void Loading_over_an_existing_intent_id_fails_without_partial_registration()
    {
        var engine = new IntentEngine();
        engine.LoadConfiguration(Valid);

        var before = engine.Intents.Count;
        var second = engine.LoadConfiguration(Valid);

        Assert.False(second.Success);
        Assert.Contains(second.Errors, e => e.Message.Contains("already registered"));
        Assert.Equal(before, engine.Intents.Count);
    }

    [Fact]
    public void Sample_configuration_file_is_valid()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "configuration", "intents", "applications.json");
        if (!File.Exists(path)) return; // sample not present in this layout

        var result = ConfigurationLoader.LoadFile(path);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
    }
}
