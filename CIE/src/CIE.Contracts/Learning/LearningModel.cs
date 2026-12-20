namespace CIE.Contracts;

/// <summary>
/// Learning is controlled: a learned phrase is NOT automatically an
/// unquestionable command. Only <see cref="LearningState.Approved"/> mappings
/// may influence recognition.
/// </summary>
public enum LearningState
{
    /// <summary>Observed once; not trusted.</summary>
    Suggested,

    /// <summary>Observed repeatedly; still needs review.</summary>
    Observed,

    /// <summary>Explicitly approved by a user or host.</summary>
    Approved,

    /// <summary>Explicitly rejected; must never match.</summary>
    Rejected
}

public sealed record LearnedPhrase(
    string Phrase,
    string IntentId,
    LearningState State,
    int Observations,
    double Confidence,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen)
{
    public override string ToString() => $"\"{Phrase}\" -> {IntentId} [{State}] x{Observations}";
}

public sealed record CorrectionRecord(
    DateTimeOffset At,
    string Input,
    string? PreviousIntentId,
    string CorrectedIntentId,
    LearningState State);

public interface ILearningStore
{
    int SchemaVersion { get; }

    /// <summary>Records a correction. Returns the resulting phrase state.</summary>
    LearnedPhrase RecordCorrection(string input, string? previousIntentId, string correctedIntentId);

    /// <summary>Approves a phrase so it may influence recognition.</summary>
    bool Approve(string phrase);

    bool Reject(string phrase);

    /// <summary>Removes a learned phrase entirely (rollback of bad learning).</summary>
    bool Forget(string phrase);

    /// <summary>Only approved phrases are returned here.</summary>
    IReadOnlyList<LearnedPhrase> ApprovedPhrases { get; }

    IReadOnlyList<LearnedPhrase> AllPhrases { get; }

    IReadOnlyList<CorrectionRecord> Corrections { get; }

    /// <summary>The approved intent for an exact phrase, or null.</summary>
    string? IntentFor(string phrase);

    string ExportJson();

    LearningImportResult ImportJson(string json);
}

public sealed record LearningImportResult(bool Success, int PhrasesLoaded, int CorrectionsLoaded, string? Error);
