using CIE.Contracts;
using CIE.Storage.Json;

namespace CIE.Learning.Review;

/// <summary>
/// In-memory learning store with versioned persistence. All mutation is funneled
/// through methods so the engine can keep its snapshot read-only. The on-disk
/// format lives in <see cref="CIE.Storage"/>; this type only handles state.
/// </summary>
public sealed class LearningStore : ILearningStore, ILearningSnapshotSource
{
    public const int CurrentSchemaVersion = JsonLearningRepository.CurrentSchemaVersion;

    private readonly Dictionary<string, LearnedPhrase> _phrases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CorrectionRecord> _corrections = new();
    private readonly object _gate = new();
    private readonly ILearningRepository _repository;

    public int SchemaVersion => CurrentSchemaVersion;

    public IReadOnlyList<LearnedPhrase> ApprovedPhrases
    {
        get
        {
            lock (_gate) return _phrases.Values.Where(p => p.State == LearningState.Approved).ToList();
        }
    }

    public IReadOnlyList<LearnedPhrase> AllPhrases
    {
        get
        {
            lock (_gate) return _phrases.Values.ToList();
        }
    }

    public IReadOnlyList<CorrectionRecord> Corrections
    {
        get
        {
            lock (_gate) return _corrections.ToList();
        }
    }

    public LearnedPhrase RecordCorrection(string input, string? previousIntentId, string correctedIntentId)
    {
        var key = Normalize(input);
        var now = DateTimeOffset.UtcNow;

        lock (_gate)
        {
            _corrections.Add(new CorrectionRecord(now, input, previousIntentId, correctedIntentId, LearningState.Suggested));

            if (_phrases.TryGetValue(key, out var existing))
            {
                var observations = existing.Observations + 1;

                // Repeated observation promotes Suggested -> Observed, but never
                // straight to Approved: approval stays an explicit act.
                var state = existing.State == LearningState.Rejected
                    ? LearningState.Rejected
                    : observations >= 3 ? LearningState.Observed : existing.State;

                var updated = existing with
                {
                    IntentId = correctedIntentId,
                    Observations = observations,
                    LastSeen = now,
                    State = state,
                    Confidence = Math.Min(1.0, existing.Confidence + 0.1)
                };

                _phrases[key] = updated;
                return updated;
            }

            var phrase = new LearnedPhrase(
                key,
                correctedIntentId,
                LearningState.Suggested,
                1,
                0.3,
                now,
                now);

            _phrases[key] = phrase;
            return phrase;
        }
    }

    public bool Approve(string phrase)
    {
        lock (_gate)
        {
            var key = Normalize(phrase);
            if (!_phrases.TryGetValue(key, out var existing)) return false;
            _phrases[key] = existing with { State = LearningState.Approved, Confidence = 1.0 };
            return true;
        }
    }

    public bool Reject(string phrase)
    {
        lock (_gate)
        {
            var key = Normalize(phrase);
            if (!_phrases.TryGetValue(key, out var existing)) return false;
            _phrases[key] = existing with { State = LearningState.Rejected };
            return true;
        }
    }

    public bool Forget(string phrase)
    {
        lock (_gate) return _phrases.Remove(Normalize(phrase));
    }

    public string? IntentFor(string phrase)
    {
        lock (_gate)
        {
            return _phrases.TryGetValue(Normalize(phrase), out var learned) &&
                   learned.State == LearningState.Approved
                ? learned.IntentId
                : null;
        }
    }

    private static string Normalize(string phrase) =>
        string.Join(' ', (phrase ?? string.Empty)
            .ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // --- persistence -------------------------------------------------------

    /// <summary>Creates a store with the default JSON repository.</summary>
    public LearningStore() : this(new JsonLearningRepository()) { }

    /// <summary>Creates a store persisting through the given repository.</summary>
    public LearningStore(ILearningRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public LearningSnapshot ExportSnapshot()
    {
        lock (_gate)
        {
            return new LearningSnapshot(
                CurrentSchemaVersion,
                _phrases.Values.ToList(),
                _corrections.ToList());
        }
    }

    public LearningImportResult ImportSnapshot(LearningSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.SchemaVersion > CurrentSchemaVersion)
        {
            return new LearningImportResult(false, 0, 0,
                $"unsupported schema version {snapshot.SchemaVersion} (max {CurrentSchemaVersion})");
        }

        lock (_gate)
        {
            foreach (var phrase in snapshot.Phrases)
            {
                var key = Normalize(phrase.Phrase);
                if (key.Length == 0) continue;
                _phrases[key] = phrase with { Phrase = key };
            }

            _corrections.AddRange(snapshot.Corrections);

            return new LearningImportResult(true, snapshot.Phrases.Count, snapshot.Corrections.Count, null);
        }
    }

    public string ExportJson() => _repository.Serialize(ExportSnapshot());

    public LearningImportResult ImportJson(string json)
    {
        var loaded = _repository.Deserialize(json);
        if (!loaded.Success || loaded.Snapshot is null)
            return new LearningImportResult(false, 0, 0, loaded.Error);

        return ImportSnapshot(loaded.Snapshot);
    }

    public void SaveTo(string path) => _repository.Save(ExportSnapshot(), path);

    public LearningImportResult LoadFrom(string path)
    {
        var loaded = _repository.Load(path);
        if (!loaded.Success || loaded.Snapshot is null)
            return new LearningImportResult(false, 0, 0, loaded.Error);

        return ImportSnapshot(loaded.Snapshot);
    }
}
