namespace CIE.Contracts;

/// <summary>
/// A format-independent snapshot of everything the engine has learned. Storage
/// implementations serialize this; they never touch <see cref="ILearningStore"/>
/// internals, which keeps the persistence format swappable (JSON now, SQLite later).
/// </summary>
public sealed record LearningSnapshot(
    int SchemaVersion,
    IReadOnlyList<LearnedPhrase> Phrases,
    IReadOnlyList<CorrectionRecord> Corrections)
{
    public static LearningSnapshot Empty(int schemaVersion) =>
        new(schemaVersion, Array.Empty<LearnedPhrase>(), Array.Empty<CorrectionRecord>());
}

/// <summary>Outcome of loading a snapshot from storage.</summary>
public sealed record LearningLoadResult(bool Success, LearningSnapshot? Snapshot, string? Error)
{
    public static LearningLoadResult Ok(LearningSnapshot snapshot) => new(true, snapshot, null);

    public static LearningLoadResult Fail(string error) => new(false, null, error);
}

/// <summary>
/// A store that can be exported to and restored from a <see cref="LearningSnapshot"/>.
/// Implemented by the learning store; consumed by repositories.
/// </summary>
public interface ILearningSnapshotSource
{
    int SchemaVersion { get; }

    LearningSnapshot ExportSnapshot();

    LearningImportResult ImportSnapshot(LearningSnapshot snapshot);
}

/// <summary>
/// Persists learning state. The interface is deliberately format-agnostic so a
/// SQLite adapter can be added later without touching the learning module.
/// </summary>
public interface ILearningRepository
{
    /// <summary>Human-readable format name, e.g. "json".</summary>
    string Format { get; }

    void Save(LearningSnapshot snapshot, string path);

    LearningLoadResult Load(string path);

    /// <summary>Serializes a snapshot to an in-memory document.</summary>
    string Serialize(LearningSnapshot snapshot);

    /// <summary>Parses an in-memory document back into a snapshot.</summary>
    LearningLoadResult Deserialize(string document);
}
