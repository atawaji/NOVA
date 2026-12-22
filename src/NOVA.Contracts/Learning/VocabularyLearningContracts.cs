namespace NOVA.Contracts.Learning;

/// <summary>
/// Review state of a learned vocabulary phrase. Only <see cref="Approved"/>
/// phrases may influence recognition; every other state is inert.
/// </summary>
public enum VocabularyLearningState
{
    /// <summary>Recorded once from an explicit correction; not trusted.</summary>
    Suggested,

    /// <summary>Observed repeatedly; still awaiting explicit review.</summary>
    Observed,

    /// <summary>Explicitly approved by the user; may influence recognition as an intent hint.</summary>
    Approved,

    /// <summary>Explicitly rejected; must never influence recognition.</summary>
    Rejected
}

/// <summary>
/// One learned phrase and the intent it maps to. A learned phrase is a declarative
/// intent hint only: it never carries parameters that bypass validation and never
/// executes anything.
/// </summary>
/// <param name="Phrase">Normalized learned phrase.</param>
/// <param name="IntentId">Target intent identifier.</param>
/// <param name="State">Review state controlling whether recognition may use it.</param>
/// <param name="Observations">Number of recorded corrections for the phrase.</param>
/// <param name="Confidence">Reviewer confidence reported by the learning store (0..1).</param>
/// <param name="FirstSeen">When the phrase was first recorded.</param>
/// <param name="LastSeen">When the phrase was most recently observed.</param>
public sealed record VocabularyEntry(
    string Phrase,
    string IntentId,
    VocabularyLearningState State,
    int Observations,
    double Confidence,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen);

/// <summary>
/// One explicit correction record. Input text is stored as vocabulary evidence,
/// not as an audit log entry.
/// </summary>
/// <param name="At">When the correction was recorded.</param>
/// <param name="Input">Normalized phrase that was corrected.</param>
/// <param name="PreviousIntentId">Previously resolved intent, when there was one.</param>
/// <param name="CorrectedIntentId">Intent the user explicitly selected.</param>
/// <param name="State">Phrase review state at the time of the correction.</param>
public sealed record VocabularyCorrection(
    DateTimeOffset At,
    string Input,
    string? PreviousIntentId,
    string CorrectedIntentId,
    VocabularyLearningState State);

/// <summary>
/// Immutable view of learned vocabulary and correction evidence. The snapshot is
/// display/review data only and contains no execution instructions.
/// </summary>
/// <param name="SchemaVersion">Version of the persisted learning schema used for this snapshot.</param>
/// <param name="Phrases">All learned phrases in deterministic display order.</param>
/// <param name="Corrections">Recorded correction evidence, oldest first.</param>
public sealed record VocabularySnapshot(
    int SchemaVersion,
    IReadOnlyList<VocabularyEntry> Phrases,
    IReadOnlyList<VocabularyCorrection> Corrections)
{
    /// <summary>Current learning schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Empty snapshot at the current schema version.</summary>
    public static VocabularySnapshot Empty { get; } = new(
        CurrentSchemaVersion,
        Array.Empty<VocabularyEntry>(),
        Array.Empty<VocabularyCorrection>());
}

/// <summary>One intent that a phrase may be approved to map to.</summary>
/// <param name="Id">Stable intent identifier.</param>
/// <param name="Name">Human-readable intent name.</param>
public sealed record VocabularyIntent(string Id, string Name);

/// <summary>Stable outcome of a vocabulary learning request.</summary>
public enum VocabularyLearningStatus
{
    /// <summary>The in-memory vocabulary change succeeded.</summary>
    Succeeded,

    /// <summary>The request was cancelled before any learning state changed.</summary>
    Cancelled,

    /// <summary>The phrase or intent failed validation; nothing changed.</summary>
    InvalidInput,

    /// <summary>The phrase is not present in the review queue.</summary>
    NotFound,

    /// <summary>The learning store failed unexpectedly; nothing changed.</summary>
    Failed
}

/// <summary>
/// Outcome of recording, approving, rejecting or forgetting a phrase.
/// </summary>
/// <param name="Success">True when the in-memory change succeeded.</param>
/// <param name="Status">Stable outcome of the request.</param>
/// <param name="Message">Safe user-facing explanation; never contains raw activity payloads.</param>
/// <param name="Snapshot">Vocabulary snapshot after the request.</param>
/// <param name="PersistenceSucceeded">
/// True when the change was also written to the learning database. False means the
/// change is in memory only and will not survive a restart.
/// </param>
public sealed record VocabularyLearningResult(
    bool Success,
    VocabularyLearningStatus Status,
    string? Message,
    VocabularySnapshot Snapshot,
    bool PersistenceSucceeded = true);

/// <summary>Stable outcome of loading the learning database.</summary>
public enum VocabularyPersistenceStatus
{
    /// <summary>The database was opened and loaded (a new empty database is also loaded).</summary>
    Loaded,

    /// <summary>The load was cancelled before any learning state changed.</summary>
    Cancelled,

    /// <summary>The database is corrupt or uses an unsupported newer schema; it was not loaded.</summary>
    InvalidFormat,

    /// <summary>The database could not be opened for an environmental reason.</summary>
    Failed
}

/// <summary>Outcome of loading the learning database.</summary>
/// <param name="Success">True when the database was loaded.</param>
/// <param name="Status">Stable outcome of the load.</param>
/// <param name="Message">Safe user-facing explanation.</param>
/// <param name="Snapshot">Vocabulary snapshot after the load attempt.</param>
public sealed record VocabularyPersistenceResult(
    bool Success,
    VocabularyPersistenceStatus Status,
    string? Message,
    VocabularySnapshot Snapshot);

/// <summary>
/// Application-level vocabulary learning service. It records explicit corrections
/// as review suggestions, requires explicit approval before a phrase may influence
/// recognition, persists review state to the local learning database and emits
/// privacy-minimized activity. It never writes executable code or executes actions.
/// </summary>
public interface IVocabularyLearningService
{
    /// <summary>Intents that phrases may be mapped to, as declared by the language service.</summary>
    IReadOnlyList<VocabularyIntent> KnownIntents { get; }

    /// <summary>Returns the current in-memory vocabulary snapshot.</summary>
    /// <returns>Immutable review snapshot.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    VocabularySnapshot GetSnapshot();

    /// <summary>Loads learned phrases and corrections from the local learning database.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The load outcome; corrupt or newer-schema databases fail closed without throwing.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    Task<VocabularyPersistenceResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Records an explicit correction as a suggestion (or updates an existing
    /// suggestion). Changing the intent of an approved phrase requires re-approval.
    /// </summary>
    /// <param name="input">Explicitly corrected phrase; treated as untrusted text.</param>
    /// <param name="previousIntentId">Previously resolved intent, when known.</param>
    /// <param name="correctedIntentId">Intent explicitly selected by the user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mutation outcome and updated snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="correctedIntentId"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    Task<VocabularyLearningResult> RecordCorrectionAsync(
        string input,
        string? previousIntentId,
        string correctedIntentId,
        CancellationToken cancellationToken = default);

    /// <summary>Approves a reviewed phrase so it may influence recognition as an intent hint.</summary>
    /// <param name="phrase">Learned phrase to approve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mutation outcome and updated snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="phrase"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    Task<VocabularyLearningResult> ApproveAsync(
        string phrase,
        CancellationToken cancellationToken = default);

    /// <summary>Rejects a phrase so it never influences recognition.</summary>
    /// <param name="phrase">Learned phrase to reject.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mutation outcome and updated snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="phrase"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    Task<VocabularyLearningResult> RejectAsync(
        string phrase,
        CancellationToken cancellationToken = default);

    /// <summary>Removes a learned phrase entirely (rollback of bad learning).</summary>
    /// <param name="phrase">Learned phrase to forget.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mutation outcome and updated snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="phrase"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    Task<VocabularyLearningResult> ForgetAsync(
        string phrase,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the mapped intent for an approved phrase, or null.</summary>
    /// <param name="phrase">Phrase to look up.</param>
    /// <returns>Approved intent identifier, or null when the phrase is not approved or unknown.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="phrase"/> is null.</exception>
    string? IntentFor(string phrase);
}

/// <summary>
/// Adapter port exposing the deterministic language engine's vocabulary learning
/// store to the application service. Implementations must only map phrases to
/// intents and must never execute actions or write executable code.
/// </summary>
public interface IVocabularyLearningStore
{
    /// <summary>Intents that phrases may be mapped to.</summary>
    IReadOnlyList<VocabularyIntent> KnownIntents { get; }

    /// <summary>Returns the adapter's current learning snapshot.</summary>
    VocabularySnapshot GetSnapshot();

    /// <summary>Records a normalized correction and returns the resulting phrase state.</summary>
    VocabularyEntry RecordCorrection(string input, string? previousIntentId, string correctedIntentId);

    /// <summary>Approves an existing phrase.</summary>
    bool Approve(string phrase);

    /// <summary>Rejects an existing phrase.</summary>
    bool Reject(string phrase);

    /// <summary>Removes an existing phrase.</summary>
    bool Forget(string phrase);

    /// <summary>Returns the intent for an approved phrase, or null.</summary>
    string? IntentFor(string phrase);

    /// <summary>True when the intent identifier is declared by the language engine.</summary>
    bool IsKnownIntent(string intentId);

    /// <summary>
    /// Replaces the adapter's learned phrases with the persisted snapshot. Used on
    /// startup to restore approved vocabulary; returns the resulting snapshot.
    /// </summary>
    VocabularySnapshot ImportSnapshot(VocabularySnapshot snapshot);
}
