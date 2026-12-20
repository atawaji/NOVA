using System.Text.Json;
using System.Text.Json.Serialization;
using CIE.Contracts;

namespace CIE.Core.Configuration;

/// <summary>
/// Declarative intent/vocabulary configuration. Definitions are validated
/// before registration so a malformed file never half-loads.
/// </summary>
public sealed class ConfigurationDocument
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("domain")] public string? Domain { get; set; }

    [JsonPropertyName("intents")] public List<IntentDto> Intents { get; set; } = new();

    [JsonPropertyName("vocabulary")] public List<VocabularyDto> Vocabulary { get; set; } = new();
}

public sealed class IntentDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    [JsonPropertyName("name")] public string? Name { get; set; }

    [JsonPropertyName("description")] public string? Description { get; set; }

    [JsonPropertyName("domain")] public string? Domain { get; set; }

    [JsonPropertyName("priority")] public double? Priority { get; set; }

    [JsonPropertyName("enabled")] public bool? Enabled { get; set; }

    [JsonPropertyName("patterns")] public List<string> Patterns { get; set; } = new();

    [JsonPropertyName("examples")] public List<string> Examples { get; set; } = new();

    [JsonPropertyName("keywords")] public List<string> Keywords { get; set; } = new();

    [JsonPropertyName("slots")] public List<SlotDto> Slots { get; set; } = new();

    [JsonPropertyName("steps")] public List<StepDto> Steps { get; set; } = new();

    [JsonPropertyName("excludes")] public List<string> Excludes { get; set; } = new();
}

public sealed class SlotDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    [JsonPropertyName("type")] public string Type { get; set; } = "Text";

    [JsonPropertyName("required")] public bool Required { get; set; } = true;

    [JsonPropertyName("prompt")] public string? Prompt { get; set; }

    [JsonPropertyName("allowed")] public List<string>? Allowed { get; set; }
}

public sealed class StepDto
{
    [JsonPropertyName("action")] public string Action { get; set; } = "";

    [JsonPropertyName("inputs")] public List<string> Inputs { get; set; } = new();

    [JsonPropertyName("permission")] public string? Permission { get; set; }

    [JsonPropertyName("risk")] public string? Risk { get; set; }
}

public sealed class VocabularyDto
{
    [JsonPropertyName("canonical")] public string Canonical { get; set; } = "";

    [JsonPropertyName("alternatives")] public List<string> Alternatives { get; set; } = new();

    [JsonPropertyName("direction")] public string Direction { get; set; } = "bidirectional";

    [JsonPropertyName("domain")] public string Domain { get; set; } = "General";

    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
}

public sealed record ConfigurationDiagnostic(string Severity, string Location, string Message);

public sealed record ConfigurationLoadResult(
    bool Success,
    IReadOnlyList<IntentDefinition> Intents,
    IReadOnlyList<SynonymMapping> Vocabulary,
    IReadOnlyList<ConfigurationDiagnostic> Diagnostics)
{
    public IEnumerable<ConfigurationDiagnostic> Errors =>
        Diagnostics.Where(d => d.Severity == "error");
}

/// <summary>Loads and validates JSON configuration.</summary>
public static class ConfigurationLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static ConfigurationLoadResult Load(string json)
    {
        var diagnostics = new List<ConfigurationDiagnostic>();
        var intents = new List<IntentDefinition>();
        var vocabulary = new List<SynonymMapping>();

        ConfigurationDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ConfigurationDocument>(json, Options);
        }
        catch (JsonException ex)
        {
            diagnostics.Add(new ConfigurationDiagnostic("error", "document", $"invalid JSON: {ex.Message}"));
            return new ConfigurationLoadResult(false, intents, vocabulary, diagnostics);
        }

        if (document is null)
        {
            diagnostics.Add(new ConfigurationDiagnostic("error", "document", "empty document"));
            return new ConfigurationLoadResult(false, intents, vocabulary, diagnostics);
        }

        if (document.SchemaVersion > 1)
            diagnostics.Add(new ConfigurationDiagnostic("error", "schemaVersion",
                $"unsupported schema version {document.SchemaVersion}"));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dto in document.Intents)
        {
            var location = $"intent '{dto.Id}'";

            if (string.IsNullOrWhiteSpace(dto.Id))
            {
                diagnostics.Add(new ConfigurationDiagnostic("error", "intent", "missing id"));
                continue;
            }

            if (!seen.Add(dto.Id))
            {
                diagnostics.Add(new ConfigurationDiagnostic("error", location, "duplicate id"));
                continue;
            }

            var builder = new IntentBuilder(dto.Id, dto.Name ?? dto.Id);

            if (dto.Description is not null) builder.Describe(dto.Description);
            if (dto.Domain is not null) builder.InDomain(dto.Domain);
            else if (document.Domain is not null) builder.InDomain(document.Domain);
            if (dto.Priority is not null) builder.WithPriority(dto.Priority.Value);
            if (dto.Enabled == false) builder.Disable();

            foreach (var example in dto.Examples) builder.WithExample(example);
            foreach (var keyword in dto.Keywords) builder.WithKeyword(keyword);
            foreach (var exclude in dto.Excludes) builder.Excludes(exclude);

            foreach (var slotDto in dto.Slots)
            {
                if (string.IsNullOrWhiteSpace(slotDto.Name))
                {
                    diagnostics.Add(new ConfigurationDiagnostic("error", location, "slot without name"));
                    continue;
                }

                if (!Enum.TryParse<SlotType>(slotDto.Type, true, out var slotType))
                {
                    diagnostics.Add(new ConfigurationDiagnostic("warning", location,
                        $"unknown slot type '{slotDto.Type}', using Text"));
                    slotType = SlotType.Text;
                }

                builder.WithSlot(new SlotDefinition(slotDto.Name, slotType, slotDto.Required, slotDto.Prompt, null, slotDto.Allowed));
            }

            foreach (var stepDto in dto.Steps)
            {
                if (string.IsNullOrWhiteSpace(stepDto.Action))
                {
                    diagnostics.Add(new ConfigurationDiagnostic("error", location, "step without action"));
                    continue;
                }

                builder.WithStep(new PlanStepDefinition(stepDto.Action, stepDto.Inputs, null, stepDto.Permission, null, null, stepDto.Risk));
            }

            foreach (var patternText in dto.Patterns)
            {
                var pattern = PatternParser.Parse(patternText, $"{dto.Id}_cfg{intents.Count}");
                if (pattern is null)
                {
                    diagnostics.Add(new ConfigurationDiagnostic("error", location, $"unparsable pattern '{patternText}'"));
                    continue;
                }

                builder.WithPattern(pattern);
            }

            if (dto.Patterns.Count == 0 && dto.Examples.Count == 0 && dto.Keywords.Count == 0)
                diagnostics.Add(new ConfigurationDiagnostic("warning", location,
                    "no patterns, examples or keywords: this intent can never match"));

            intents.Add(builder.Build());
        }

        foreach (var dto in document.Vocabulary)
        {
            if (string.IsNullOrWhiteSpace(dto.Canonical))
            {
                diagnostics.Add(new ConfigurationDiagnostic("error", "vocabulary", "missing canonical"));
                continue;
            }

            vocabulary.Add(new SynonymMapping(
                dto.Canonical,
                dto.Alternatives,
                string.Equals(dto.Direction, "oneway", StringComparison.OrdinalIgnoreCase)
                    ? SynonymDirection.OneWay
                    : SynonymDirection.Bidirectional,
                Enum.TryParse<VocabularyDomain>(dto.Domain, true, out var domain) ? domain : VocabularyDomain.General,
                dto.Enabled,
                "configuration"));
        }

        var success = diagnostics.All(d => d.Severity != "error");
        return new ConfigurationLoadResult(success, intents, vocabulary, diagnostics);
    }

    public static ConfigurationLoadResult LoadFile(string path) =>
        File.Exists(path)
            ? Load(File.ReadAllText(path))
            : new ConfigurationLoadResult(false, Array.Empty<IntentDefinition>(), Array.Empty<SynonymMapping>(),
                new[] { new ConfigurationDiagnostic("error", path, "file not found") });
}

/// <summary>
/// Parses a compact textual pattern: words, [optional], (a|b) alternatives and
/// {slot:Type}. Deliberately small and predictable.
/// </summary>
public static class PatternParser
{
    public static IntentPattern? Parse(string text, string id)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var parts = new List<PatternPart>();
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '[')
            {
                var end = text.IndexOf(']', i);
                if (end < 0) return null;
                var words = text[(i + 1)..end].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                parts.Add(PatternPart.Optional(words));
                i = end + 1;
                continue;
            }

            if (c == '(')
            {
                var end = text.IndexOf(')', i);
                if (end < 0) return null;
                var alternatives = text[(i + 1)..end].Split('|', StringSplitOptions.RemoveEmptyEntries);
                parts.Add(PatternPart.Alternative(alternatives));
                i = end + 1;
                continue;
            }

            if (c == '{')
            {
                var end = text.IndexOf('}', i);
                if (end < 0) return null;
                var body = text[(i + 1)..end];
                var pieces = body.Split(':', 2);
                var slotType = pieces.Length > 1 && Enum.TryParse<SlotType>(pieces[1], true, out var parsed)
                    ? parsed
                    : SlotType.Text;
                parts.Add(PatternPart.Slot(pieces[0], slotType));
                i = end + 1;
                continue;
            }

            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not '[' and not '(' and not '{') i++;
            parts.Add(PatternPart.Word(text[start..i]));
        }

        return parts.Count == 0 ? null : new IntentPattern(id, parts);
    }
}
