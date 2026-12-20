using CIE.Contracts;
using CIE.Core.Configuration;
using CIE.Core.Engine;
using CIE.Core.Samples;
using CIE.Learning.Review;
using CIE.Planning.Plans;

namespace CIE.Cli;

public static class Program
{
    public static int Main(string[] args)
    {
        var storePath = GetOption(args, "--store") ?? "cie-learning.json";
        var strict = args.Contains("--strict", StringComparer.OrdinalIgnoreCase);

        var learning = new LearningStore();
        if (File.Exists(storePath))
        {
            var loaded = learning.LoadFrom(storePath);
            if (!loaded.Success) Console.Error.WriteLine($"learning load failed: {loaded.Error}");
        }

        var options = new EngineOptions
        {
            Scoring = strict ? ScoringProfile.Strict : ScoringProfile.Default
        };

        // With --config the engine is built purely from configuration; without it
        // the built-in demo domain is used.
        var configPath = GetOption(args, "--config");
        var engine = new IntentEngine(options);

        if (configPath is not null)
        {
            var load = engine.LoadConfigurationFile(configPath);
            if (!load.Success)
            {
                Console.Error.WriteLine($"configuration FAILED: {string.Join("; ", load.Errors.Select(e => e.Message))}");
                return 1;
            }

            Console.WriteLine($"configuration: {load.Intents.Count} intents, {load.Vocabulary.Count} vocabulary groups from {configPath}");
        }
        else
        {
            engine = DemoDomain.Create(options);
        }

        var session = engine.CreateSession("cli");

        Console.WriteLine("CIE — Custom Intent Engine");
        Console.WriteLine($"intents: {engine.Intents.Count}   session: {session.Id}   profile: {(strict ? "strict" : "default")}");
        Console.WriteLine("Type text to interpret. Commands: :help :why <text> :teach <text> => <intent> :approve <text> :vocab :plan :new :quit");
        Console.WriteLine();

        while (true)
        {
            Console.Write("> ");
            var line = Console.ReadLine();
            if (line is null) break;
            line = line.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith(':'))
            {
                if (HandleCommand(engine, session, learning, line, storePath)) continue;
                break;
            }

            var result = engine.Interpret(line, session);
            Print(result);
        }

        learning.SaveTo(storePath);
        return 0;
    }

    private static bool HandleCommand(IIntentEngine engine, IConversationSession session, LearningStore learning, string line, string storePath)
    {
        var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();
        var rest = parts.Length > 1 ? parts[1] : "";

        switch (command)
        {
            case ":quit":
            case ":exit":
                return false;

            case ":help":
                Console.WriteLine("  :why <text>          full score breakdown");
                Console.WriteLine("  :teach <text> => <intent>   record a correction");
                Console.WriteLine("  :approve <text>      approve a learned phrase");
                Console.WriteLine("  :vocab               vocabulary + learning summary");
                Console.WriteLine("  :plan <text>         show the JSON plan");
                Console.WriteLine("  :new                 start a fresh session");
                Console.WriteLine("  :quit");
                return true;

            case ":new":
                session.Reset();
                Console.WriteLine($"  session reset ({session.Id})");
                return true;

            case ":why":
            {
                var result = engine.Interpret(rest, session);
                Console.WriteLine($"  outcome: {result.Outcome}");
                Console.WriteLine($"  language: {result.Language}");
                Console.WriteLine($"  entities: {(result.Entities.Count == 0 ? "none" : string.Join(", ", result.Entities))}");
                Console.WriteLine($"  confidence: {result.Confidence}");
                foreach (var reason in result.Confidence.Reasons) Console.WriteLine($"    - {reason}");
                Console.WriteLine("  candidates:");
                foreach (var candidate in result.Candidates)
                {
                    Console.WriteLine($"    {candidate.IntentId} {candidate.Score:0.000}");
                    foreach (var evidence in candidate.Evidence)
                        Console.WriteLine($"      {evidence}");
                }

                Console.WriteLine($"  explanation: {result.Explanation}");
                return true;
            }

            case ":teach":
            {
                var arrow = rest.IndexOf("=>", StringComparison.Ordinal);
                if (arrow < 0)
                {
                    Console.WriteLine("  usage: :teach <text> => <intent-id>");
                    return true;
                }

                var text = rest[..arrow].Trim();
                var intentId = rest[(arrow + 2)..].Trim();
                var phrase = learning.RecordCorrection(text, null, intentId);
                Console.WriteLine($"  learned: \"{phrase.Phrase}\" -> {phrase.IntentId} [{phrase.State}] (approve with :approve {phrase.Phrase})");
                return true;
            }

            case ":approve":
            {
                var ok = learning.Approve(rest);
                Console.WriteLine(ok ? $"  approved: {rest}" : $"  no learned phrase \"{rest}\"");
                return true;
            }

            case ":vocab":
            {
                var synonyms = engine is IntentEngine concrete ? concrete.Synonyms : null;
                Console.WriteLine($"  synonym groups: {synonyms?.Mappings.Count ?? 0}");
                Console.WriteLine($"  learned phrases: {learning.AllPhrases.Count} (approved: {learning.ApprovedPhrases.Count})");
                foreach (var phrase in learning.AllPhrases.Take(10))
                    Console.WriteLine($"    {phrase}");
                return true;
            }

            case ":plan":
            {
                var result = engine.Interpret(rest, session);
                Console.WriteLine(result.Plan is null
                    ? $"  no plan (outcome: {result.Outcome})"
                    : ActionPlanner.Serialize(result.Plan));
                return true;
            }

            default:
                Console.WriteLine($"  unknown command {command}");
                return true;
        }
    }

    private static void Print(InterpretationResult result)
    {
        Console.WriteLine($"  outcome: {result.Outcome}");

        if (result.IntentId is not null)
            Console.WriteLine($"  intent: {result.IntentId}  score: {result.Score:0.000}");

        Console.WriteLine($"  confidence: {result.Confidence}");
        foreach (var reason in result.Confidence.Reasons) Console.WriteLine($"    - {reason}");

        if (result.Language.Kind != UtteranceKind.Unknown)
            Console.WriteLine($"  language: {result.Language}");

        if (result.Entities.Count > 0)
            Console.WriteLine($"  entities: {string.Join(", ", result.Entities)}");

        if (result.Slots.Count > 0)
            Console.WriteLine($"  slots: {string.Join(", ", result.Slots.Values)}");

        if (result.Turn?.Prompt is not null)
            Console.WriteLine($"  ask: {result.Turn.Prompt}");

        if (result.Turn?.Action == DialogueAction.Disambiguate && result.Candidates.Count > 0)
            Console.WriteLine($"  options: {string.Join(" | ", result.Candidates.Select(c => $"{c.IntentId} ({c.Score:0.00})"))}");

        if (result.Plan is not null)
            Console.WriteLine($"  plan: {result.Plan}");

        Console.WriteLine();
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];

        return null;
    }
}
