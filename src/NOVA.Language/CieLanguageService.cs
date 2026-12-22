using System.Collections.Concurrent;
using CIE.Contracts;
using CIE.Core.Configuration;
using CIE.Core.Samples;
using CIE.Planning.Plans;
using CIE.Storage.Json;
using NOVA.Contracts.Language;
using NOVA.Contracts.Learning;

namespace NOVA.Language;

/// <summary>
/// Adapts the vendored Custom Intent Engine to NOVA's <see cref="ILanguageService"/>
/// contract. The engine is deterministic and returns declarative results only; this
/// adapter never executes OS actions, and the <see cref="InterpretationEnvelope"/> it
/// produces carries no execution authority.
/// </summary>
/// <remarks>
/// One instance owns one engine and the sessions created from it. Sessions are
/// isolated conversations; a session created by this instance is rejected by any
/// other instance. The adapter holds no dialogue state itself. It also exposes the
/// engine's review-gated learning store through <see cref="IVocabularyLearningStore"/>
/// and only lets approved phrases act as declarative intent hints when the engine
/// cannot otherwise recognize an input. Unapproved, rejected and unknown phrases
/// never affect recognition.
/// </remarks>
public sealed class CieLanguageService : ILanguageService, IVocabularyLearningStore
{
    private readonly IIntentEngine _engine;
    private readonly ConcurrentDictionary<string, CieLanguageSession> _sessions =
        new(StringComparer.Ordinal);

    /// <summary>Creates a language service over the given engine instance.</summary>
    /// <param name="engine">Configured intent engine. The service does not dispose or reconfigure it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="engine"/> is null.</exception>
    public CieLanguageService(IIntentEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
    }

    /// <summary>
    /// Creates a language service over the built-in deterministic demo domain.
    /// Callers can still load additional declarative intents through
    /// <see cref="LoadIntentConfiguration"/>.
    /// </summary>
    /// <returns>A language service using the vendored demo configuration.</returns>
    public static CieLanguageService CreateDefault() => new(DemoDomain.Create());

    /// <inheritdoc />
    public ILanguageSession CreateSession()
    {
        var id = Guid.NewGuid().ToString("N");
        var inner = _engine.CreateSession(id);
        var session = new CieLanguageSession(this, id, inner);
        _sessions[id] = session;
        return session;
    }

    /// <inheritdoc />
    public InterpretationEnvelope Interpret(ILanguageSession session, string input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var owned = RequireOwned(session);

        // Cancellation is checked by the engine before it reasons about the input,
        // so an OperationCanceledException means no interpretation was produced.
        var result = _engine.Interpret(input, owned.Inner, cancellationToken);
        var correlationId = Guid.NewGuid().ToString("N");
        var learned = TryApplyApprovedLearning(result, owned.Id, correlationId);
        if (learned is not null)
        {
            return learned;
        }

        return InterpretationMapper.ToEnvelope(result, owned.Id, correlationId, _engine);
    }

    /// <inheritdoc />
    public IReadOnlyList<VocabularyIntent> KnownIntents =>
        _engine.Intents
            .Where(intent => intent.Enabled)
            .Select(intent => new VocabularyIntent(intent.Id, intent.Name))
            .ToArray();

    /// <inheritdoc />
    public VocabularySnapshot GetSnapshot()
    {
        var phrases = _engine.Learning.AllPhrases
            .Select(MapEntry)
            .ToArray();
        var corrections = _engine.Learning.Corrections
            .Select(correction => new VocabularyCorrection(
                correction.At,
                correction.Input,
                correction.PreviousIntentId,
                correction.CorrectedIntentId,
                MapState(correction.State)))
            .ToArray();
        return new VocabularySnapshot(
            VocabularySnapshot.CurrentSchemaVersion,
            phrases,
            corrections);
    }

    /// <inheritdoc />
    public VocabularyEntry RecordCorrection(
        string input,
        string? previousIntentId,
        string correctedIntentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(correctedIntentId);

        var phrase = _engine.Learning.RecordCorrection(input, previousIntentId, correctedIntentId);
        return MapEntry(phrase);
    }

    /// <inheritdoc />
    public bool Approve(string phrase) => _engine.Learning.Approve(phrase);

    /// <inheritdoc />
    public bool Reject(string phrase) => _engine.Learning.Reject(phrase);

    /// <inheritdoc />
    public bool Forget(string phrase) => _engine.Learning.Forget(phrase);

    /// <inheritdoc />
    public string? IntentFor(string phrase) => _engine.Learning.IntentFor(phrase);

    /// <inheritdoc />
    public bool IsKnownIntent(string intentId) =>
        !string.IsNullOrWhiteSpace(intentId)
        && _engine.Intents.Any(intent =>
            intent.Enabled && string.Equals(intent.Id, intentId, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public VocabularySnapshot ImportSnapshot(VocabularySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        foreach (var existing in _engine.Learning.AllPhrases.ToArray())
        {
            _engine.Learning.Forget(existing.Phrase);
        }

        var phrases = snapshot.Phrases
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Phrase)
                && !string.IsNullOrWhiteSpace(entry.IntentId)
                && IsKnownIntent(entry.IntentId))
            .Select(entry => new LearnedPhrase(
                entry.Phrase,
                entry.IntentId,
                MapState(entry.State),
                Math.Max(1, entry.Observations),
                Math.Clamp(entry.Confidence, 0.0, 1.0),
                entry.FirstSeen,
                entry.LastSeen))
            .ToArray();

        // The CIE snapshot schema has its own version; NOVA's persisted schema is
        // mapped into it here so the adapter never exposes engine types.
        var cieSnapshot = new LearningSnapshot(
            JsonLearningRepository.CurrentSchemaVersion,
            phrases,
            Array.Empty<CorrectionRecord>());
        var json = new JsonLearningRepository().Serialize(cieSnapshot);
        var result = _engine.Learning.ImportJson(json);
        if (!result.Success)
        {
            throw new InvalidOperationException(
                $"The vocabulary snapshot could not be imported: {result.Error}");
        }

        return GetSnapshot();
    }

    private InterpretationEnvelope? TryApplyApprovedLearning(
        InterpretationResult result,
        string sessionId,
        string correlationId)
    {
        if (!_engine.Options.UseApprovedLearning)
        {
            return null;
        }

        // Learning may only assist a genuinely unknown utterance. It never
        // overrides an existing interpretation, question, negation or report.
        if (result.Outcome != InterpretationOutcome.Unknown)
        {
            return null;
        }

        var signals = result.Language;
        if (signals.IsQuestion || signals.IsNegated || signals.IsPastTense || signals.IsConditional)
        {
            return null;
        }

        if (!signals.IsCommand && signals.Kind != UtteranceKind.Unknown)
        {
            return null;
        }

        var intentId = _engine.Learning.IntentFor(result.NormalizedText);
        if (string.IsNullOrWhiteSpace(intentId))
        {
            return null;
        }

        var intent = _engine.Intents.FirstOrDefault(candidate =>
            candidate.Enabled && string.Equals(candidate.Id, intentId, StringComparison.OrdinalIgnoreCase));
        if (intent is null)
        {
            return null;
        }

        if (intent.RequiredSlots.Any())
        {
            var prompt = BuildMissingSlotPrompt(intent);
            return InterpretationMapper.ToLearnedRecognizedEnvelope(
                result,
                sessionId,
                correlationId,
                intent,
                prompt);
        }

        var plan = new ActionPlanner().Build(
            intent,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            0.5);
        return InterpretationMapper.ToLearnedPlanEnvelope(
            result,
            sessionId,
            correlationId,
            intent,
            plan);
    }

    private static string BuildMissingSlotPrompt(IntentDefinition intent)
    {
        var missing = intent.RequiredSlots
            .Select(slot => string.IsNullOrWhiteSpace(slot.Prompt) ? slot.Name : slot.Prompt!.Trim())
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToArray();
        var detail = missing.Length == 0
            ? "required information is still missing"
            : string.Join(" ", missing);
        return $"Approved vocabulary suggests this phrase means \"{intent.Name}\" ({intent.Id}), "
            + $"but it still needs more information: {detail}";
    }

    private static VocabularyEntry MapEntry(LearnedPhrase phrase) =>
        new(
            phrase.Phrase,
            phrase.IntentId,
            MapState(phrase.State),
            phrase.Observations,
            phrase.Confidence,
            phrase.FirstSeen,
            phrase.LastSeen);

    private static VocabularyLearningState MapState(LearningState state) => state switch
    {
        LearningState.Suggested => VocabularyLearningState.Suggested,
        LearningState.Observed => VocabularyLearningState.Observed,
        LearningState.Approved => VocabularyLearningState.Approved,
        LearningState.Rejected => VocabularyLearningState.Rejected,
        _ => throw new InvalidOperationException($"Unsupported learning state '{state}'.")
    };

    private static LearningState MapState(VocabularyLearningState state) => state switch
    {
        VocabularyLearningState.Suggested => LearningState.Suggested,
        VocabularyLearningState.Observed => LearningState.Observed,
        VocabularyLearningState.Approved => LearningState.Approved,
        VocabularyLearningState.Rejected => LearningState.Rejected,
        _ => throw new InvalidOperationException($"Unsupported learning state '{state}'.")
    };

    /// <inheritdoc />
    public IntentConfigurationResult LoadIntentConfiguration(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return MapConfiguration(_engine.LoadConfiguration(json));
    }

    /// <inheritdoc />
    public IntentConfigurationResult LoadIntentConfigurationFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return MapConfiguration(_engine.LoadConfigurationFile(filePath));
    }

    /// <inheritdoc />
    public void CloseSession(ILanguageSession session)
    {
        var owned = RequireOwned(session);
        _sessions.TryRemove(owned.Id, out _);
    }

    private CieLanguageSession RequireOwned(ILanguageSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session is CieLanguageSession candidate
            && ReferenceEquals(candidate.Owner, this)
            && _sessions.TryGetValue(candidate.Id, out var current)
            && ReferenceEquals(current, candidate))
        {
            return candidate;
        }

        throw new ForeignLanguageSessionException(
            session.Id ?? string.Empty,
            "The session is not owned by this language service or has been closed.");
    }

    private static IntentConfigurationResult MapConfiguration(ConfigurationLoadResult result)
    {
        var issues = result.Diagnostics
            .Select(d => new IntentConfigurationIssue(
                string.Equals(d.Severity, "error", StringComparison.OrdinalIgnoreCase)
                    ? ConfigurationIssueSeverity.Error
                    : ConfigurationIssueSeverity.Warning,
                d.Location,
                d.Message))
            .ToArray();

        return new IntentConfigurationResult(result.Success, issues);
    }
}
