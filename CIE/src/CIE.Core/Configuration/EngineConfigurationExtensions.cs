using CIE.Contracts;
using CIE.Core.Engine;
using CIE.Core.Sessions;

namespace CIE.Core.Configuration;

/// <summary>
/// Applies a validated configuration document to an engine. Registration is
/// all-or-nothing: a document with errors registers nothing.
/// </summary>
public static class EngineConfigurationExtensions
{
    public static ConfigurationLoadResult LoadConfiguration(this IIntentEngine engine, string json)
    {
        var result = ConfigurationLoader.Load(json);
        if (!result.Success) return result;

        var diagnostics = new List<ConfigurationDiagnostic>(result.Diagnostics);

        // Registration must be all-or-nothing: check for collisions before
        // touching the engine, so a bad document never half-loads.
        var existing = engine.Intents.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var intent in result.Intents)
        {
            if (existing.Contains(intent.Id))
                diagnostics.Add(new ConfigurationDiagnostic("error", $"intent '{intent.Id}'",
                    "an intent with this id is already registered"));
        }

        if (diagnostics.Any(d => d.Severity == "error"))
            return new ConfigurationLoadResult(false, result.Intents, result.Vocabulary, diagnostics);

        foreach (var mapping in result.Vocabulary)
        {
            if (engine is not IntentEngine concrete) continue;

            var report = concrete.Synonyms.Add(mapping);
            foreach (var warning in report.Warnings)
                diagnostics.Add(new ConfigurationDiagnostic("warning", $"vocabulary '{mapping.Canonical}'", warning));
        }

        foreach (var intent in result.Intents)
            engine.RegisterIntent(intent);

        return new ConfigurationLoadResult(true, result.Intents, result.Vocabulary, diagnostics);
    }

    public static ConfigurationLoadResult LoadConfigurationFile(this IIntentEngine engine, string path)
    {
        var result = ConfigurationLoader.LoadFile(path);
        if (!result.Success) return result;

        return engine.LoadConfiguration(File.ReadAllText(path));
    }
}
