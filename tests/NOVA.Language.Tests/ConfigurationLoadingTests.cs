using CIE.Core.Samples;
using NOVA.Contracts.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>Declarative intent configuration through the NOVA boundary.</summary>
public sealed class ConfigurationLoadingTests
{
    private const string PingConfiguration = """
        {
          "intents": [
            {
              "id": "demo.ping",
              "name": "Ping target",
              "patterns": ["ping {target:Text}"],
              "examples": ["ping server"],
              "slots": [
                { "name": "target", "type": "Text", "required": true, "prompt": "Which target should I ping?" }
              ],
              "steps": [
                { "action": "demo.target.ping", "inputs": ["target"], "permission": "demo.read", "risk": "low" }
              ]
            }
          ]
        }
        """;

    private static CieLanguageService NewService() => new(DemoDomain.Create());

    [Fact]
    public void Valid_configuration_registers_a_new_intent_and_drives_recognition()
    {
        var service = NewService();
        var session = service.CreateSession();

        var before = service.Interpret(session, "ping server");
        Assert.Equal(LanguageOutcome.Unknown, before.Outcome);

        var load = service.LoadIntentConfiguration(PingConfiguration);
        Assert.True(load.Success);
        Assert.Empty(load.Errors);

        var after = service.Interpret(session, "ping server");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, after.Outcome);
        Assert.Equal("demo.ping", after.IntentId);
        var step = Assert.Single(Assert.IsType<PlanProposal>(after.ProposedPlan).Steps);
        Assert.Equal("demo.target.ping", step.CapabilityId);
        Assert.Equal("server", step.Parameters["target"]);
        Assert.Equal("demo.read", step.Permission);
        Assert.Equal("low", step.Risk);
    }

    [Fact]
    public void Missing_slot_in_configured_intent_uses_the_configured_prompt()
    {
        var service = NewService();
        var session = service.CreateSession();
        Assert.True(service.LoadIntentConfiguration(PingConfiguration).Success);

        var ask = service.Interpret(session, "ping");

        Assert.Equal(LanguageOutcome.NeedsClarification, ask.Outcome);
        Assert.Equal("Which target should I ping?", Assert.IsType<DialoguePrompt>(ask.Prompt).Text);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"schemaVersion\": 2, \"intents\": []}")]
    public void Invalid_document_fails_without_registering_anything(string json)
    {
        var service = NewService();
        var session = service.CreateSession();

        var load = service.LoadIntentConfiguration(json);

        Assert.False(load.Success);
        Assert.NotEmpty(load.Errors);
        Assert.All(load.Issues, issue => Assert.True(Enum.IsDefined(issue.Severity)));
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, "ping server").Outcome);
    }

    [Fact]
    public void Partially_valid_document_registers_nothing_at_all()
    {
        const string partiallyInvalid = """
            {
              "intents": [
                { "id": "demo.ping", "patterns": ["ping {target:Text}"], "slots": [{ "name": "target", "type": "Text" }] },
                { "id": "demo.broken", "patterns": ["[unclosed"] }
              ]
            }
            """;
        var service = NewService();
        var session = service.CreateSession();

        var load = service.LoadIntentConfiguration(partiallyInvalid);

        Assert.False(load.Success);
        Assert.NotEmpty(load.Errors);
        Assert.Equal(LanguageOutcome.Unknown, service.Interpret(session, "ping server").Outcome);
    }

    [Fact]
    public void Duplicate_intent_id_is_rejected_without_replacing_the_existing_intent()
    {
        var service = NewService();
        var session = service.CreateSession();
        Assert.True(service.LoadIntentConfiguration(PingConfiguration).Success);

        var second = service.LoadIntentConfiguration(PingConfiguration);

        Assert.False(second.Success);
        Assert.Contains(second.Errors, issue => issue.Message.Contains("already registered", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(LanguageOutcome.ReadyForPlanning, service.Interpret(session, "ping server").Outcome);
    }

    [Fact]
    public void Missing_configuration_file_is_a_failed_result_not_an_exception()
    {
        var service = NewService();
        var missing = Path.Combine(Path.GetTempPath(), "nova-tests-" + Guid.NewGuid().ToString("N"), "missing.json");

        var load = service.LoadIntentConfigurationFile(missing);

        Assert.False(load.Success);
        Assert.NotEmpty(load.Errors);
    }

    [Fact]
    public void Configuration_file_is_loaded_from_disk_using_a_temporary_directory()
    {
        var service = NewService();
        var session = service.CreateSession();
        var directory = Path.Combine(Path.GetTempPath(), "nova-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "ping.json");
            File.WriteAllText(path, PingConfiguration);

            var load = service.LoadIntentConfigurationFile(path);

            Assert.True(load.Success);
            Assert.Empty(load.Errors);
            Assert.Equal("demo.ping", service.Interpret(session, "ping server").IntentId);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
