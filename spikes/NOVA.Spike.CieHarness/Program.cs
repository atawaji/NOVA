using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using CIE.Core.Samples;
using NOVA.Contracts.Language;
using NOVA.Language;

namespace NOVA.Spike.CieHarness;

internal static class Program
{
    private static readonly HashSet<string> ForbiddenExecutionMembers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Execute", "ExecuteAsync", "Start", "StartAsync", "Launch", "LaunchAsync",
        "Invoke", "InvokeAsync", "Run", "RunAsync", "Spawn", "Kill", "Shell",
    };

    public static async Task<int> Main(string[] args)
    {
        try
        {
            var reportPath = Path.GetFullPath(GetOption(args, "--report")
                ?? Path.Combine(FindRepoRoot(), "artifacts", "phase0", "spike-c-report.json"));

            var processIdsBefore = Process.GetProcesses().Select(p => p.Id).ToHashSet();
            var service = new CieLanguageService(DemoDomain.Create());
            var first = service.CreateSession();
            var second = service.CreateSession();

            if (string.Equals(first.Id, second.Id, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The two sessions were not isolated.");
            }

            // Session 1: one known intent through the real CIE engine and NOVA adapter.
            var known = service.Interpret(first, "open notepad");
            Require(known.Outcome == LanguageOutcome.ReadyForPlanning, "Known intent was not ready for planning.");
            Require(known.SessionId == first.Id, "Known intent was stamped with the wrong session.");
            Require(known.IntentId == "application.open", "Known intent resolved to the wrong intent identifier.");
            Require(known.Move == DialogueMove.Execute, "Known intent returned an unexpected dialogue move.");
            var knownPlan = known.ProposedPlan ?? throw new InvalidOperationException("Known intent did not produce a declarative plan proposal.");
            var knownStep = knownPlan.Steps.Count == 1
                ? knownPlan.Steps[0]
                : throw new InvalidOperationException("Known intent did not produce exactly one step.");
            Require(knownStep.CapabilityId == "application.launch", "Known intent proposed the wrong capability.");
            Require(knownStep.Parameters.TryGetValue("application", out var application) && application == "notepad",
                "Known intent did not map the typed application parameter.");

            // Session 2: missing slot asks a clarification and the follow-up resolves in the same session.
            var clarify = service.Interpret(second, "open an application");
            Require(clarify.Outcome == LanguageOutcome.NeedsClarification, "Missing slot did not ask for clarification.");
            Require(clarify.Move == DialogueMove.AskForSlot, "Missing slot did not use AskForSlot.");
            Require(clarify.Prompt is not null && clarify.Prompt.SlotName == "application", "Clarification prompt did not name the application slot.");
            Require(clarify.ProposedPlan is null, "Clarification wrongly carried a plan.");
            Require(second.HasPendingQuestion, "Clarification did not leave a pending question on session 2.");
            Require(!first.HasPendingQuestion, "Clarification leaked pending state into session 1.");

            var followUp = service.Interpret(second, "notepad");
            Require(followUp.Outcome == LanguageOutcome.ReadyForPlanning, "Follow-up did not resolve the clarification.");
            Require(followUp.IsFollowUp, "Follow-up was not marked as a follow-up.");
            Require(followUp.IntentId == "application.open", "Follow-up resolved the wrong intent.");
            var followUpPlan = followUp.ProposedPlan ?? throw new InvalidOperationException("Follow-up did not produce a plan proposal.");
            Require(followUpPlan.Steps.Count == 1 && followUpPlan.Steps[0].Parameters["application"] == "notepad",
                "Follow-up plan did not carry the answered slot.");
            Require(!second.HasPendingQuestion, "Follow-up did not clear the pending question.");

            // Isolation proof: the follow-up answer is not valid in the unrelated session.
            var isolated = service.Interpret(first, "notepad");
            Require(isolated.Outcome != LanguageOutcome.ReadyForPlanning && isolated.ProposedPlan is null,
                "Session 1 wrongly accepted session 2's follow-up.");

            var processIdsAfter = Process.GetProcesses().Select(p => p.Id).ToHashSet();
            var newProcessIds = processIdsAfter.Except(processIdsBefore).ToArray();
            Require(newProcessIds.Length == 0, "The language harness started an OS process.");

            var languageReferences = typeof(CieLanguageService).Assembly.GetReferencedAssemblies()
                .Select(a => a.Name ?? string.Empty)
                .ToArray();
            var forbiddenReferences = languageReferences
                .Where(name => name.StartsWith("System.Diagnostics.Process", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("System.Management", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("System.Management.Automation", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("CIE.Cli", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Require(forbiddenReferences.Length == 0, "NOVA.Language references a process or automation assembly.");

            var contractTypes = typeof(InterpretationEnvelope).Assembly.GetTypes()
                .Where(t => t.Namespace == "NOVA.Contracts.Language")
                .ToArray();
            Require(contractTypes.Length > 0, "No language contracts were found.");
            var forbiddenMembers = contractTypes
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => ForbiddenExecutionMembers.Contains(m.Name))
                    .Select(m => $"{t.Name}.{m.Name}"))
                .ToArray();
            Require(forbiddenMembers.Length == 0, "Language contracts expose an execution-named member.");

            var report = new Dictionary<string, object?>
            {
                ["spike"] = "C - CIE adapter console harness",
                ["schemaVersion"] = 1,
                ["generatedUtc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["command"] = Environment.CommandLine,
                ["engine"] = "CIE (vendored net8.0 assemblies) consumed by NOVA.Language net10.0 adapter",
                ["sessions"] = new Dictionary<string, object?>
                {
                    ["count"] = 2,
                    ["isolated"] = true,
                    ["firstSessionId"] = first.Id,
                    ["secondSessionId"] = second.Id,
                },
                ["knownIntent"] = new Dictionary<string, object?>
                {
                    ["input"] = known.Input,
                    ["outcome"] = known.Outcome.ToString(),
                    ["intentId"] = known.IntentId,
                    ["move"] = known.Move.ToString(),
                    ["proposedCapability"] = knownStep.CapabilityId,
                    ["proposedApplication"] = application,
                    ["planIsDeclarativeOnly"] = true,
                    ["confidenceLevel"] = known.Confidence.Level.ToString(),
                    ["score"] = known.Score,
                },
                ["clarification"] = new Dictionary<string, object?>
                {
                    ["input"] = clarify.Input,
                    ["outcome"] = clarify.Outcome.ToString(),
                    ["move"] = clarify.Move.ToString(),
                    ["promptText"] = clarify.Prompt?.Text,
                    ["slotName"] = clarify.Prompt?.SlotName,
                    ["proposedPlan"] = clarify.ProposedPlan is null ? null : "present",
                    ["followUpInput"] = followUp.Input,
                    ["followUpOutcome"] = followUp.Outcome.ToString(),
                    ["followUpIsFollowUp"] = followUp.IsFollowUp,
                    ["followUpIntentId"] = followUp.IntentId,
                    ["followUpPlanPresent"] = followUp.ProposedPlan is not null,
                },
                ["noOsAction"] = new Dictionary<string, object?>
                {
                    ["processCountBefore"] = processIdsBefore.Count,
                    ["processCountAfter"] = processIdsAfter.Count,
                    ["newProcessCount"] = newProcessIds.Length,
                    ["languageAssemblyReferencesProcessOrAutomation"] = false,
                    ["languageContractExecutionMembers"] = Array.Empty<string>(),
                    ["envelopeCarriesExecutionAuthority"] = false,
                },
            };

            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            }) + Environment.NewLine);

            Console.WriteLine($"Known intent: {known.IntentId} -> {knownStep.CapabilityId} ({known.Outcome})");
            Console.WriteLine($"Clarification: {clarify.Prompt?.Text} then follow-up '{followUp.Input}' -> {followUp.IntentId}");
            Console.WriteLine($"Sessions: {first.Id}, {second.Id}; new OS processes: {newProcessIds.Length}");
            Console.WriteLine($"Report: {reportPath}");
            Console.WriteLine("SPIKE C PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SPIKE C FAIL: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "NOVA.sln")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate the NOVA repository root.");
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"Option {name} requires a value.");
                }
                return args[i + 1];
            }
        }
        return null;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
