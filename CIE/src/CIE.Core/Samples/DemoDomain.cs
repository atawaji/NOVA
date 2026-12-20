using CIE.Contracts;
using CIE.Core.Engine;

namespace CIE.Core.Samples;

/// <summary>
/// A demonstration domain: applications, files, system and communication.
/// Intents are declared, not hard-coded into the engine.
/// </summary>
public static class DemoDomain
{
    public static IntentEngine Create(EngineOptions? options = null)
    {
        var engine = new IntentEngine(options ?? new EngineOptions());

        RegisterVocabulary(engine);
        RegisterSlotPrompts(engine);
        RegisterApplicationIntents(engine);
        RegisterFileIntents(engine);
        RegisterSystemIntents(engine);
        RegisterCommunicationIntents(engine);

        return engine;
    }

    private static void RegisterVocabulary(IntentEngine engine)
    {
        engine.AddSynonyms("open", VocabularyDomain.Applications, "launch", "start", "run", "activate");
        engine.AddSynonyms("close", VocabularyDomain.Applications, "exit", "quit", "terminate", "shut");
        engine.AddSynonyms("search", VocabularyDomain.Files, "find", "locate", "look");
        engine.AddSynonyms("file", VocabularyDomain.Files, "document", "doc");
        engine.AddSynonyms("folder", VocabularyDomain.Files, "directory", "dir");
        engine.AddSynonyms("computer", VocabularyDomain.System, "pc", "machine", "system");
        engine.AddSynonyms("delete", VocabularyDomain.Files, "remove", "erase");
    }

    private static void RegisterSlotPrompts(IntentEngine engine)
    {
        engine.Dialogue
            .AskFor("application", "Which application should I open?")
            .AskFor("file", "Which file do you mean?")
            .AskFor("folder", "Which folder should I search?");
    }

    private static void RegisterApplicationIntents(IntentEngine engine)
    {
        engine.RegisterIntent(new IntentBuilder("application.open", "Open application")
            .Describe("Launch an application by name")
            .InDomain("Applications")
            .WithPriority(1.2)
            .WithPattern(PatternBuilder.Create()
                .Optional("please")
                .Alternative("open", "launch", "start", "run", "activate")
                .Slot("application", SlotType.Application)
                .Build("open_app"))
            .WithExample("open notepad")
            .WithExample("launch calculator")
            .WithKeyword("open", "launch", "start")
            .Requires("application", SlotType.Application, "Which application should I open?")
            .WithStep("application.launch", "application")
            .WithMetadata("risk", "low"));

        engine.RegisterIntent(new IntentBuilder("application.close", "Close application")
            .Describe("Close a running application")
            .InDomain("Applications")
            .WithPattern(PatternBuilder.Create()
                .Optional("please")
                .Alternative("close", "exit", "quit", "terminate", "shut")
                .Slot("application", SlotType.Application)
                .Build("close_app"))
            .WithExample("close notepad")
            .WithKeyword("close", "exit", "quit")
            .Requires("application", SlotType.Application, "Which application should I close?")
            .WithStep("application.close", "application")
            .Excludes("application.open"));

        engine.RegisterIntent(new IntentBuilder("application.status", "Application status")
            .Describe("Ask whether an application is running")
            .InDomain("Applications")
            .WithPattern(PatternBuilder.Create()
                .Optional("is", "why", "how")
                .Word("is")
                .Slot("application", SlotType.Application)
                .Alternative("open", "running", "active")
                .Build("app_status"))
            .WithExample("is notepad open")
            .WithKeyword("running", "active")
            .Requires("application", SlotType.Application));
    }

    private static void RegisterFileIntents(IntentEngine engine)
    {
        engine.RegisterIntent(new IntentBuilder("file.search", "Search files")
            .Describe("Find a file by name")
            .InDomain("Files")
            .WithPattern(PatternBuilder.Create()
                .Optional("please")
                .Alternative("search", "find", "locate", "look")
                .Optional("for")
                .Slot("file", SlotType.Text)
                .Build("search_file"))
            .WithExample("find a file")
            .WithExample("search for report")
            .WithKeyword("search", "find", "locate")
            .Requires("file", SlotType.Text, "Which file do you mean?")
            .WithStep("file.search", "file"));

        engine.RegisterIntent(new IntentBuilder("file.delete", "Delete file")
            .Describe("Delete a file")
            .InDomain("Files")
            .WithPriority(1.1)
            .WithPattern(PatternBuilder.Create()
                .Optional("please")
                .Alternative("delete", "remove", "erase")
                .Slot("file", SlotType.Text)
                .Build("delete_file"))
            .WithExample("delete report.txt")
            .WithKeyword("delete", "remove")
            .Requires("file", SlotType.Text, "Which file should I delete?")
            .WithStep(new PlanStepDefinition("file.delete", new[] { "file" }, Permission: "filesystem.write", Risk: "high")));
    }

    private static void RegisterSystemIntents(IntentEngine engine)
    {
        engine.RegisterIntent(new IntentBuilder("system.shutdown", "Shut down computer")
            .Describe("Shut down or restart the computer")
            .InDomain("System")
            .WithPattern(PatternBuilder.Create()
                .Optional("please")
                .Alternative("shutdown", "shut", "restart", "reboot")
                .Optional("down")
                .Optional("the")
                .Alternative("computer", "pc", "machine", "system")
                .Build("shutdown"))
            .WithExample("shut down the computer")
            .WithKeyword("shutdown", "restart", "reboot")
            .WithStep(new PlanStepDefinition("system.shutdown", Array.Empty<string>(), Permission: "system.power", Risk: "critical")));

        engine.RegisterIntent(new IntentBuilder("system.volume", "Set volume")
            .Describe("Change the system volume")
            .InDomain("System")
            .WithPattern(PatternBuilder.Create()
                .Alternative("set", "change", "turn")
                .Optional("the")
                .Word("volume")
                .Optional("to")
                .Slot("level", SlotType.Number)
                .Build("volume"))
            .WithExample("set volume to 50")
            .WithKeyword("volume", "loud", "quiet")
            .Requires("level", SlotType.Number, "What volume level (0-100)?")
            .WithStep("system.volume", "level"));
    }

    private static void RegisterCommunicationIntents(IntentEngine engine)
    {
        engine.RegisterIntent(new IntentBuilder("communication.email", "Send email")
            .Describe("Send an email")
            .InDomain("Communication")
            .WithPattern(PatternBuilder.Create()
                .Optional("please")
                .Alternative("send", "write", "compose")
                .Optional("an")
                .Word("email")
                .Optional("to")
                .Slot("recipient", SlotType.Email)
                .Build("email"))
            .WithExample("send an email to bob@example.com")
            .WithKeyword("email", "mail")
            .Requires("recipient", SlotType.Email, "Who should receive the email?")
            .WithStep(new PlanStepDefinition("communication.email.send", new[] { "recipient" }, Permission: "network.send", Risk: "medium")));

        engine.RegisterIntent(new IntentBuilder("help", "Help")
            .Describe("Ask what the assistant can do")
            .InDomain("General")
            .WithPattern(PatternBuilder.Create().Word("help").Build("help_bare"))
            .WithPattern(PatternBuilder.Create()
                .Word("what")
                .Alternative("can", "could")
                .Word("you")
                .Word("do")
                .Build("capabilities"))
            .WithExample("what can you do")
            .WithExample("help"));
    }
}
