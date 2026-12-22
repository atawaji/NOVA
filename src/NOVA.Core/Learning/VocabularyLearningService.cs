using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Learning;
using NOVA.Core.Activity;

namespace NOVA.Core.Learning;

/// <summary>
/// Application-level vocabulary learning service. It records explicit corrections
/// as review suggestions, requires explicit approval before a phrase may influence
/// recognition, persists review state in a versioned local SQLite database and
/// emits privacy-minimized activity. It never writes executable code, never puts
/// raw phrases into activity metadata and never executes actions.
/// </summary>
public sealed class VocabularyLearningService : IVocabularyLearningService, IDisposable
{
    /// <summary>Maximum accepted phrase length in characters.</summary>
    public const int MaxPhraseLength = 200;

    /// <summary>Maximum accepted intent identifier length in characters.</summary>
    public const int MaxIntentIdLength = 128;

    private static readonly Regex IntentIdPattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._-]*$",
        RegexOptions.CultureInvariant);

    private readonly IVocabularyLearningStore _store;
    private readonly IActivityService _activity;
    private readonly string _databasePath;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly List<VocabularyCorrection> _corrections = [];
    private VocabularyDatabase? _database;
    private bool _disposed;

    /// <summary>Creates a vocabulary learning service.</summary>
    /// <param name="store">Language adapter learning store; the only component that talks to the engine.</param>
    /// <param name="activity">Activity service for privacy-minimized learning events.</param>
    /// <param name="databasePath">Path to the local learning SQLite database.</param>
    /// <param name="timeProvider">Optional clock for correction timestamps.</param>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> or <paramref name="activity"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="databasePath"/> is null or whitespace.</exception>
    public VocabularyLearningService(
        IVocabularyLearningStore store,
        IActivityService activity,
        string databasePath,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        _store = store;
        _activity = activity;
        _databasePath = Path.GetFullPath(databasePath);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Path of the local learning database.</summary>
    public string DatabasePath => _databasePath;

    /// <inheritdoc />
    public IReadOnlyList<VocabularyIntent> KnownIntents => _store.KnownIntents;

    /// <inheritdoc />
    public VocabularySnapshot GetSnapshot()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync)
        {
            return CreateSnapshotLocked();
        }
    }

    /// <inheritdoc />
    public async Task<VocabularyPersistenceResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new VocabularyPersistenceResult(
                false,
                VocabularyPersistenceStatus.Cancelled,
                "Loading learned vocabulary was cancelled. No learning state changed.",
                GetSnapshot());
        }

        VocabularyPersistenceResult result;
        var activity = new List<ActivityEventDraft>();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            try
            {
                var database = VocabularyDatabase.Open(_databasePath);
                try
                {
                    var phrases = database.LoadPhrases();
                    var corrections = database.LoadCorrections();
                    _store.ImportSnapshot(new VocabularySnapshot(
                        VocabularySnapshot.CurrentSchemaVersion,
                        phrases,
                        Array.Empty<VocabularyCorrection>()));

                    var previous = _database;
                    _database = database;
                    previous?.Dispose();

                    lock (_sync)
                    {
                        _corrections.Clear();
                        _corrections.AddRange(corrections);
                    }

                    var snapshot = GetSnapshot();
                    var metadata = new Dictionary<string, string>
                    {
                        ["phraseCount"] = snapshot.Phrases.Count.ToString(CultureInfo.InvariantCulture),
                        ["correctionCount"] = snapshot.Corrections.Count.ToString(CultureInfo.InvariantCulture),
                        ["schemaVersion"] = VocabularyDatabase.CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture)
                    };
                    activity.Add(new ActivityEventDraft(
                        "learning",
                        "learning.store.loaded",
                        ActivityStatus.Succeeded,
                        ActivitySeverity.Information,
                        Actor: "system",
                        TargetSummary: "learned vocabulary store",
                        Metadata: metadata));
                    result = new VocabularyPersistenceResult(
                        true,
                        VocabularyPersistenceStatus.Loaded,
                        snapshot.Phrases.Count == 0
                            ? "No learned phrases are stored yet."
                            : $"Loaded {snapshot.Phrases.Count} learned phrase(s).",
                        snapshot);
                }
                catch
                {
                    database.Dispose();
                    throw;
                }
            }
            catch (VocabularySchemaVersionException ex)
            {
                ClearStateAfterFailedLoad();
                var snapshot = GetSnapshot();
                activity.Add(new ActivityEventDraft(
                    "learning",
                    "learning.store.loadFailed",
                    ActivityStatus.Failed,
                    ActivitySeverity.Warning,
                    Actor: "system",
                    TargetSummary: "learned vocabulary store",
                    Metadata: new Dictionary<string, string>
                    {
                        ["reason"] = "unsupportedSchemaVersion",
                        ["databaseVersion"] = ex.DatabaseVersion.ToString(CultureInfo.InvariantCulture),
                        ["supportedVersion"] = ex.SupportedVersion.ToString(CultureInfo.InvariantCulture)
                    }));
                result = new VocabularyPersistenceResult(
                    false,
                    VocabularyPersistenceStatus.InvalidFormat,
                    "The vocabulary database uses a newer schema version and was not loaded. No learned phrases are active.",
                    snapshot);
            }
            catch (Exception ex)
            {
                ClearStateAfterFailedLoad();
                var snapshot = GetSnapshot();
                activity.Add(new ActivityEventDraft(
                    "learning",
                    "learning.store.loadFailed",
                    ActivityStatus.Failed,
                    ActivitySeverity.Warning,
                    Actor: "system",
                    TargetSummary: "learned vocabulary store",
                    Metadata: new Dictionary<string, string>
                    {
                        ["reason"] = "storageError",
                        ["errorType"] = ex.GetType().Name
                    }));
                result = new VocabularyPersistenceResult(
                    false,
                    VocabularyPersistenceStatus.Failed,
                    "The vocabulary database could not be read. No learned phrases are active.",
                    snapshot);
            }
        }
        finally
        {
            _gate.Release();
        }

        foreach (var draft in activity)
        {
            await RecordActivitySafeAsync(draft).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<VocabularyLearningResult> RecordCorrectionAsync(
        string input,
        string? previousIntentId,
        string correctedIntentId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(correctedIntentId);
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return CancelledResult("Recording the correction was cancelled. No learning state changed.");
        }

        VocabularyLearningResult result;
        var activity = new List<ActivityEventDraft>();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var phrase = NormalizePhrase(input);
            if (phrase.Length == 0)
            {
                return Invalid("Enter a phrase before recording a correction.");
            }

            if (phrase.Length > MaxPhraseLength)
            {
                return Invalid($"The phrase exceeds the maximum supported length of {MaxPhraseLength} characters.");
            }

            if (!IsValidIntentId(correctedIntentId))
            {
                return Invalid("Select a valid intent identifier for the correction.");
            }

            if (!_store.IsKnownIntent(correctedIntentId))
            {
                return Invalid("The selected intent is not declared by the language service.");
            }

            if (!string.IsNullOrWhiteSpace(previousIntentId)
                && (!IsValidIntentId(previousIntentId) || !_store.IsKnownIntent(previousIntentId)))
            {
                return Invalid("The previous intent identifier is not valid.");
            }

            var existing = FindEntryLocked(phrase);
            if (existing is { State: VocabularyLearningState.Approved }
                && !string.Equals(existing.IntentId, correctedIntentId, StringComparison.OrdinalIgnoreCase))
            {
                // A changed mapping is new evidence and must be reviewed again.
                _store.Forget(phrase);
            }

            var recorded = _store.RecordCorrection(phrase, previousIntentId, correctedIntentId);
            if (existing is { State: VocabularyLearningState.Approved }
                && string.Equals(existing.IntentId, correctedIntentId, StringComparison.OrdinalIgnoreCase))
            {
                // Repeating the same approved correction must not silently drop approval.
                _store.Approve(phrase);
                recorded = FindEntryLocked(phrase) ?? recorded;
            }

            var correction = new VocabularyCorrection(
                _timeProvider.GetUtcNow(),
                phrase,
                previousIntentId,
                correctedIntentId,
                recorded.State);
            lock (_sync)
            {
                _corrections.Add(correction);
            }

            var persisted = TryPersistLocked(
                database => database.SavePhraseAndCorrection(recorded, correction),
                activity);

            var snapshot = GetSnapshot();
            activity.Add(new ActivityEventDraft(
                "learning",
                "learning.correction.recorded",
                ActivityStatus.Succeeded,
                ActivitySeverity.Information,
                Actor: "user",
                TargetSummary: $"learned phrase for intent {recorded.IntentId}",
                Metadata: new Dictionary<string, string>
                {
                    ["intentId"] = recorded.IntentId,
                    ["state"] = recorded.State.ToString(),
                    ["observations"] = recorded.Observations.ToString(CultureInfo.InvariantCulture),
                    ["phraseLength"] = phrase.Length.ToString(CultureInfo.InvariantCulture),
                    ["hadPreviousIntent"] = string.IsNullOrWhiteSpace(previousIntentId) ? "false" : "true"
                }));

            var message = recorded.State == VocabularyLearningState.Rejected
                ? "The phrase remains rejected and will not affect recognition."
                : recorded.State == VocabularyLearningState.Approved
                    ? "The approved phrase was updated and remains active for recognition."
                    : "The phrase was recorded as a suggestion. It will not affect recognition until you approve it.";
            if (!persisted)
            {
                message += " The learning database could not be saved, so this change is in memory only.";
            }

            result = new VocabularyLearningResult(
                true,
                VocabularyLearningStatus.Succeeded,
                message,
                snapshot,
                persisted);
        }
        catch (Exception ex)
        {
            activity.Add(new ActivityEventDraft(
                "learning",
                "learning.correction.recorded",
                ActivityStatus.Failed,
                ActivitySeverity.Error,
                Actor: "user",
                TargetSummary: "record vocabulary correction",
                Metadata: new Dictionary<string, string>
                {
                    ["reason"] = "learningError",
                    ["errorType"] = ex.GetType().Name
                }));
            result = new VocabularyLearningResult(
                false,
                VocabularyLearningStatus.Failed,
                "The correction could not be recorded. No learning state changed.",
                GetSnapshot(),
                false);
        }
        finally
        {
            _gate.Release();
        }

        foreach (var draft in activity)
        {
            await RecordActivitySafeAsync(draft).ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc />
    public Task<VocabularyLearningResult> ApproveAsync(
        string phrase,
        CancellationToken cancellationToken = default) =>
        MutatePhraseAsync(phrase, VocabularyMutation.Approve, cancellationToken);

    /// <inheritdoc />
    public Task<VocabularyLearningResult> RejectAsync(
        string phrase,
        CancellationToken cancellationToken = default) =>
        MutatePhraseAsync(phrase, VocabularyMutation.Reject, cancellationToken);

    /// <inheritdoc />
    public Task<VocabularyLearningResult> ForgetAsync(
        string phrase,
        CancellationToken cancellationToken = default) =>
        MutatePhraseAsync(phrase, VocabularyMutation.Forget, cancellationToken);

    /// <inheritdoc />
    public string? IntentFor(string phrase)
    {
        ArgumentNullException.ThrowIfNull(phrase);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = NormalizePhrase(phrase);
        return normalized.Length == 0 ? null : _store.IntentFor(normalized);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_sync)
        {
            _corrections.Clear();
            _database?.Dispose();
            _database = null;
        }

        _gate.Dispose();
    }

    private async Task<VocabularyLearningResult> MutatePhraseAsync(
        string phrase,
        VocabularyMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(phrase);
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return CancelledResult("The vocabulary change was cancelled. No learning state changed.");
        }

        VocabularyLearningResult result;
        var activity = new List<ActivityEventDraft>();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var normalized = NormalizePhrase(phrase);
            if (normalized.Length == 0 || normalized.Length > MaxPhraseLength)
            {
                return Invalid("Select a valid learned phrase.");
            }

            var existing = FindEntryLocked(normalized);
            if (existing is null)
            {
                result = new VocabularyLearningResult(
                    false,
                    VocabularyLearningStatus.NotFound,
                    "The phrase is not in the learned vocabulary.",
                    GetSnapshot(),
                    true);
                return result;
            }

            bool changed;
            string action;
            string targetSummary;
            VocabularyEntry? updated = null;
            switch (mutation)
            {
                case VocabularyMutation.Approve:
                    changed = _store.Approve(normalized);
                    action = "learning.phrase.approved";
                    targetSummary = $"approved learned phrase for intent {existing.IntentId}";
                    break;
                case VocabularyMutation.Reject:
                    changed = _store.Reject(normalized);
                    action = "learning.phrase.rejected";
                    targetSummary = $"rejected learned phrase for intent {existing.IntentId}";
                    break;
                case VocabularyMutation.Forget:
                    changed = _store.Forget(normalized);
                    action = "learning.phrase.forgotten";
                    targetSummary = $"forgot learned phrase for intent {existing.IntentId}";
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported mutation '{mutation}'.");
            }

            if (!changed)
            {
                result = new VocabularyLearningResult(
                    false,
                    VocabularyLearningStatus.Failed,
                    "The learned phrase could not be updated.",
                    GetSnapshot(),
                    true);
                return result;
            }

            if (mutation != VocabularyMutation.Forget)
            {
                updated = FindEntryLocked(normalized);
            }

            var persisted = TryPersistLocked(
                database =>
                {
                    if (mutation == VocabularyMutation.Forget)
                    {
                        database.DeletePhrase(normalized);
                    }
                    else if (updated is not null)
                    {
                        database.UpsertPhrase(updated);
                    }
                },
                activity);

            var snapshot = GetSnapshot();
            activity.Add(new ActivityEventDraft(
                "learning",
                action,
                ActivityStatus.Succeeded,
                ActivitySeverity.Information,
                Actor: "user",
                TargetSummary: targetSummary,
                Metadata: new Dictionary<string, string>
                {
                    ["intentId"] = existing.IntentId,
                    ["state"] = (mutation == VocabularyMutation.Forget
                        ? VocabularyLearningState.Rejected
                        : updated?.State ?? existing.State).ToString(),
                    ["observations"] = existing.Observations.ToString(CultureInfo.InvariantCulture),
                    ["phraseLength"] = normalized.Length.ToString(CultureInfo.InvariantCulture)
                }));

            var message = mutation switch
            {
                VocabularyMutation.Approve =>
                    "The phrase is approved. Recognition may now use it as a declarative intent hint; it still never executes anything.",
                VocabularyMutation.Reject =>
                    "The phrase is rejected and will not influence recognition unless you explicitly approve it again.",
                _ =>
                    "The phrase was forgotten and removed from the learned vocabulary."
            };
            if (!persisted)
            {
                message += " The learning database could not be saved, so this change is in memory only.";
            }

            result = new VocabularyLearningResult(
                true,
                VocabularyLearningStatus.Succeeded,
                message,
                snapshot,
                persisted);
        }
        catch (Exception ex)
        {
            activity.Add(new ActivityEventDraft(
                "learning",
                "learning.phrase.updated",
                ActivityStatus.Failed,
                ActivitySeverity.Error,
                Actor: "user",
                TargetSummary: "update learned vocabulary",
                Metadata: new Dictionary<string, string>
                {
                    ["reason"] = "learningError",
                    ["errorType"] = ex.GetType().Name
                }));
            result = new VocabularyLearningResult(
                false,
                VocabularyLearningStatus.Failed,
                "The learned phrase could not be updated. No learning state changed.",
                GetSnapshot(),
                false);
        }
        finally
        {
            _gate.Release();
        }

        foreach (var draft in activity)
        {
            await RecordActivitySafeAsync(draft).ConfigureAwait(false);
        }

        return result;
    }

    private void ClearStateAfterFailedLoad()
    {
        // Fail closed: a database that cannot be read must not leave stale
        // approved phrases active or let writes continue against a bad file.
        _store.ImportSnapshot(VocabularySnapshot.Empty);
        lock (_sync)
        {
            _corrections.Clear();
            _database?.Dispose();
            _database = null;
        }
    }

    private VocabularySnapshot CreateSnapshotLocked()
    {
        var phrases = _store.GetSnapshot().Phrases
            .OrderBy(entry => StateOrder(entry.State))
            .ThenBy(entry => entry.Phrase, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var corrections = _corrections.ToArray();
        return new VocabularySnapshot(
            VocabularySnapshot.CurrentSchemaVersion,
            phrases,
            corrections);
    }

    private VocabularyEntry? FindEntryLocked(string phrase) =>
        _store.GetSnapshot().Phrases.FirstOrDefault(entry =>
            string.Equals(entry.Phrase, phrase, StringComparison.OrdinalIgnoreCase));

    private bool TryPersistLocked(Action<VocabularyDatabase> persist, List<ActivityEventDraft> activity)
    {
        try
        {
            var database = _database ??= VocabularyDatabase.Open(_databasePath);
            persist(database);
            return true;
        }
        catch (Exception ex)
        {
            activity.Add(new ActivityEventDraft(
                "learning",
                "learning.store.saveFailed",
                ActivityStatus.Failed,
                ActivitySeverity.Warning,
                Actor: "system",
                TargetSummary: "learned vocabulary store",
                Metadata: new Dictionary<string, string>
                {
                    ["reason"] = "storageError",
                    ["errorType"] = ex.GetType().Name
                }));
            return false;
        }
    }

    private VocabularyLearningResult Invalid(string message) =>
        new(false, VocabularyLearningStatus.InvalidInput, message, GetSnapshot(), true);

    private VocabularyLearningResult CancelledResult(string message) =>
        new(false, VocabularyLearningStatus.Cancelled, message, GetSnapshot(), true);

    private async Task RecordActivitySafeAsync(ActivityEventDraft draft)
    {
        try
        {
            await _activity.RecordAsync(draft).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Activity recording must never break vocabulary review or recovery.
        }
    }

    private static int StateOrder(VocabularyLearningState state) => state switch
    {
        VocabularyLearningState.Suggested => 0,
        VocabularyLearningState.Observed => 1,
        VocabularyLearningState.Approved => 2,
        VocabularyLearningState.Rejected => 3,
        _ => 4
    };

    private static string NormalizePhrase(string input) =>
        string.Join(
            ' ',
            input.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool IsValidIntentId(string? intentId) =>
        !string.IsNullOrWhiteSpace(intentId)
        && intentId.Length <= MaxIntentIdLength
        && IntentIdPattern.IsMatch(intentId);

    private enum VocabularyMutation
    {
        Approve,
        Reject,
        Forget
    }
}
