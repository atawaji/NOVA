using System.Text.Json;
using System.Text.Json.Serialization;
using CIE.Contracts;

namespace CIE.Storage.Json;

/// <summary>
/// JSON implementation of <see cref="ILearningRepository"/>. Owns the on-disk
/// document shape and its schema version; the learning module only sees snapshots.
/// </summary>
public sealed class JsonLearningRepository : ILearningRepository
{
    public const int CurrentSchemaVersion = 2;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public string Format => "json";

    public void Save(LearningSnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        // Write to a temporary file first so a crash mid-write cannot corrupt an
        // existing learning file.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Serialize(snapshot));
        File.Move(temporary, path, overwrite: true);
    }

    public LearningLoadResult Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return LearningLoadResult.Fail("no path given");
        if (!File.Exists(path)) return LearningLoadResult.Fail("file not found");

        try
        {
            return Deserialize(File.ReadAllText(path));
        }
        catch (IOException ex)
        {
            return LearningLoadResult.Fail($"cannot read file: {ex.Message}");
        }
    }

    public string Serialize(LearningSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var document = new Document
        {
            SchemaVersion = snapshot.SchemaVersion,
            Phrases = snapshot.Phrases.Select(p => new PhraseDto
            {
                Phrase = p.Phrase,
                Intent = p.IntentId,
                State = p.State.ToString(),
                Observations = p.Observations,
                Confidence = p.Confidence,
                FirstSeen = p.FirstSeen,
                LastSeen = p.LastSeen
            }).ToList(),
            Corrections = snapshot.Corrections.Select(c => new CorrectionDto
            {
                At = c.At,
                Input = c.Input,
                Previous = c.PreviousIntentId,
                Corrected = c.CorrectedIntentId
            }).ToList()
        };

        return JsonSerializer.Serialize(document, WriteOptions);
    }

    public LearningLoadResult Deserialize(string document)
    {
        if (string.IsNullOrWhiteSpace(document)) return LearningLoadResult.Fail("empty document");

        Document? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Document>(document);
        }
        catch (JsonException ex)
        {
            return LearningLoadResult.Fail($"invalid json: {ex.Message}");
        }

        if (parsed is null) return LearningLoadResult.Fail("empty document");

        if (parsed.SchemaVersion > CurrentSchemaVersion)
        {
            return LearningLoadResult.Fail(
                $"unsupported schema version {parsed.SchemaVersion} (max {CurrentSchemaVersion})");
        }

        var now = DateTimeOffset.UtcNow;

        var phrases = parsed.Phrases
            .Where(p => !string.IsNullOrWhiteSpace(p.Phrase))
            .Select(p => new LearnedPhrase(
                p.Phrase,
                p.Intent,
                Enum.TryParse<LearningState>(p.State, true, out var state) ? state : LearningState.Suggested,
                p.Observations,
                p.Confidence,
                p.FirstSeen == default ? now : p.FirstSeen,
                p.LastSeen == default ? now : p.LastSeen))
            .ToList();

        var corrections = parsed.Corrections
            .Select(c => new CorrectionRecord(
                c.At == default ? now : c.At,
                c.Input,
                c.Previous,
                c.Corrected,
                LearningState.Suggested))
            .ToList();

        return LearningLoadResult.Ok(new LearningSnapshot(parsed.SchemaVersion, phrases, corrections));
    }

    private sealed class Document
    {
        [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        [JsonPropertyName("phrases")] public List<PhraseDto> Phrases { get; set; } = new();
        [JsonPropertyName("corrections")] public List<CorrectionDto> Corrections { get; set; } = new();
    }

    private sealed class PhraseDto
    {
        [JsonPropertyName("phrase")] public string Phrase { get; set; } = "";
        [JsonPropertyName("intent")] public string Intent { get; set; } = "";
        [JsonPropertyName("state")] public string State { get; set; } = "Suggested";
        [JsonPropertyName("observations")] public int Observations { get; set; }
        [JsonPropertyName("confidence")] public double Confidence { get; set; }
        [JsonPropertyName("firstSeen")] public DateTimeOffset FirstSeen { get; set; }
        [JsonPropertyName("lastSeen")] public DateTimeOffset LastSeen { get; set; }
    }

    private sealed class CorrectionDto
    {
        [JsonPropertyName("at")] public DateTimeOffset At { get; set; }
        [JsonPropertyName("input")] public string Input { get; set; } = "";
        [JsonPropertyName("previous")] public string? Previous { get; set; }
        [JsonPropertyName("corrected")] public string Corrected { get; set; } = "";
    }
}
