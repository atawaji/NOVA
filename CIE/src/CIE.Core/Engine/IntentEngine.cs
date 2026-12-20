using CIE.Classification.Confidence;
using CIE.Classification.Scoring;
using CIE.Core.Sessions;
using CIE.Contracts;
using CIE.Dialogue.Orchestration;
using CIE.Entities.Extraction;
using CIE.Entities.Validation;
using CIE.Intents.Matching;
using CIE.Learning.Review;
using CIE.Planning.Plans;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using CIE.Understanding.Negation;
using CIE.Vocabulary.Synonyms;

namespace CIE.Core.Engine;

/// <summary>
/// The single public entry point. The engine holds shared, read-only intent
/// definitions and services; every conversation lives in its own session.
/// </summary>
public sealed class IntentEngine : IIntentEngine
{
    private readonly List<IntentDefinition> _intents = new();
    private readonly EntityExtractor _entities;
    private readonly ISynonymDictionary _synonyms;
    private readonly ITextNormalizer _normalizer;
    private readonly ITokenizer _tokenizer;
    private readonly ILanguageAnalyzer _language;
    private readonly IPatternMatcher _matcher;
    private readonly IScorer _scorer;
    private readonly IConfidenceEvaluator _confidence;
    private readonly AmbiguityResolver _ambiguity;
    private readonly IActionPlanner _planner;
    private readonly ISlotValidator _slotValidator;
    private readonly DialogueManager _dialogue;
    private readonly ILearningStore _learning;
    private readonly List<DiagnosticEvent> _diagnostics = new();
    private readonly object _gate = new();
    private readonly Guid _instanceId = Guid.NewGuid();

    private long _interpretations;
    private long _rejected;
    private long _ambiguous;
    private long _plansCreated;

    public IntentEngine(EngineOptions? options = null, ILearningStore? learning = null)
    {
        Options = options ?? new EngineOptions();
        _learning = learning ?? new LearningStore();
        _synonyms = new SynonymDictionary();
        _normalizer = new TextNormalizer();
        _tokenizer = new Tokenizer();
        _language = new LanguageAnalyzer();
        _matcher = new PatternMatcher(_synonyms);
        _scorer = new Scorer(_matcher, Options.Scoring);
        _confidence = new ConfidenceEvaluator();
        _ambiguity = new AmbiguityResolver();
        _planner = new ActionPlanner();
        _slotValidator = new SlotValidator();
        _entities = new EntityExtractor();
        _dialogue = new DialogueManager();
    }

    public EngineOptions Options { get; }

    public IReadOnlyList<IntentDefinition> Intents
    {
        get
        {
            lock (_gate) return _intents.ToList();
        }
    }

    public IReadOnlyList<EntityTypeDefinition> EntityTypes => _entities.Types;

    public ILearningStore Learning => _learning;

    public ISynonymDictionary Synonyms => _synonyms;

    public DialogueManager Dialogue => _dialogue;

    public EngineDiagnosticsSnapshot Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return new EngineDiagnosticsSnapshot
                {
                    Interpretations = _interpretations,
                    Rejected = _rejected,
                    Ambiguous = _ambiguous,
                    PlansCreated = _plansCreated,
                    Recent = _diagnostics.TakeLast(50).ToList()
                };
            }
        }
    }

    // --- registration ------------------------------------------------------

    public void RegisterIntent(IntentDefinition definition)
    {
        lock (_gate)
        {
            if (_intents.Any(i => string.Equals(i.Id, definition.Id, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Intent '{definition.Id}' is already registered.");

            _intents.Add(definition);
            _dialogue.RegisterIntent(definition);
            Log("intent", $"registered {definition.Id}");
        }
    }

    public void RegisterIntent(IntentBuilder builder) => RegisterIntent(builder.Build());

    public void RegisterEntityType(EntityTypeDefinition definition) => _entities.Register(definition);

    public void AddSynonyms(string canonical, VocabularyDomain domain, params string[] alternatives)
    {
        var report = _synonyms.Add(new SynonymMapping(canonical, alternatives, SynonymDirection.Bidirectional, domain));
        foreach (var warning in report.Warnings) Log("vocabulary", warning);
    }

    public void LoadVocabulary(string json)
    {
        var report = _synonyms.ImportJson(json);
        foreach (var warning in report.Warnings) Log("vocabulary", warning);
    }

    // --- sessions ----------------------------------------------------------

    public IConversationSession CreateSession() => CreateSession(Guid.NewGuid().ToString("N"));

    public IConversationSession CreateSession(string sessionId) =>
        new ConversationSession(sessionId, new SessionState(sessionId, Options.ContextRetention), _instanceId);

    // --- interpretation ----------------------------------------------------

    public InterpretationResult Interpret(string input, IConversationSession session) =>
        Interpret(input, session, CancellationToken.None);

    public InterpretationResult Interpret(string input, IConversationSession session, CancellationToken cancellationToken)
    {
        if (session is not ConversationSession concrete)
            throw new ArgumentException("Session was not created by this engine.", nameof(session));

        if (concrete.Owner != _instanceId)
            throw new ArgumentException("Session belongs to a different engine instance.", nameof(session));

        cancellationToken.ThrowIfCancellationRequested();

        var state = concrete.SessionState;
        var normalized = _normalizer.Normalize(input ?? string.Empty);
        var tokens = _tokenizer.Tokenize(normalized);
        var entities = _entities.Extract(normalized, tokens);
        var language = _language.Analyze(input ?? string.Empty, tokens);

        Log("interpret", $"input=\"{normalized.Text}\" kind={language.Kind}");

        // 1. Recognition: every enabled intent produces evidence.
        var ranked = Rank(normalized, tokens, entities, language, state);
        var top = ranked.FirstOrDefault();

        // 2. Confidence and ambiguity.
        var confidence = _confidence.Evaluate(ranked, language, Options.Scoring);
        var ambiguity = _ambiguity.Resolve(ranked, Options.Scoring, Options.MaxCandidates);

        // 3. Approved learning may only *assist* recognition, never override it blindly.
        var learnedIntentId = Options.UseApprovedLearning ? _learning.IntentFor(normalized.Text) : null;

        // 4. Dialogue decides the next move. Pending questions and negation are
        // handled inside Advance; the score gate only applies to a NEW topic.
        DialogueTurn? turn = null;

        if (top is not null || state.HasPendingQuestion)
        {
            turn = _dialogue.Advance(
                state,
                ranked,
                ambiguity,
                confidence,
                language,
                _slotValidator,
                tokens,
                Options.MinimumScore);
        }

        // 5. Outcome. A completed follow-up carries its own verdict: the slot
        // answer itself has no intent evidence, so the turn's assessment wins.
        var effectiveConfidence = turn?.Confidence is { } turnConfidence &&
                                  turn.Action is DialogueAction.Execute or DialogueAction.Rejected
            ? turnConfidence
            : confidence;

        var outcome = DetermineOutcome(top, effectiveConfidence, ambiguity, language, turn);

        // A completed turn is only actionable when the interpretation is trusted.
        // A weak match must never produce a plan.
        if (outcome == InterpretationOutcome.ReadyForPlanning &&
            effectiveConfidence.Level is ConfidenceLevel.None or ConfidenceLevel.Low)
        {
            outcome = InterpretationOutcome.Unknown;
            turn = turn is null ? null : turn with { Action = DialogueAction.None };
        }

        // 6. Plan only for actionable, complete results.
        ActionPlan? plan = null;
        if (outcome == InterpretationOutcome.ReadyForPlanning && turn?.IntentId is not null)
        {
            var intent = FindIntent(turn.IntentId);
            if (intent is not null)
            {
                var slots = turn.Slots.ToDictionary(kv => kv.Key, kv => kv.Value.Normalized ?? kv.Value.Raw, StringComparer.OrdinalIgnoreCase);
                // The plan belongs to the RESOLVED intent, so it carries that
                // intent's earned score — not the slot answer's own confidence
                // ("75" scores nothing, which would report a plan at ~0.00).
                plan = _planner.Build(intent, slots, effectiveConfidence.Score);
                lock (_gate) _plansCreated++;
            }
        }

        // 7. Record history. A completed follow-up resolves the intent that was
        // pending, which may not be the top-ranked candidate for the answer text
        // ("75" scores nothing), so prefer the turn's resolved intent.
        var resolvedIntentId = turn?.IntentId ?? top?.Intent.Id;
        var resolvedIntent = resolvedIntentId is null ? null : FindIntent(resolvedIntentId);

        // The reported score describes the intent that was resolved. When the
        // turn resolved something other than the top candidate, the utterance's
        // own top score is unrelated to it, so the turn's score is used instead.
        var resolvedScore = turn?.Confidence.Score ?? top?.Score ?? 0;

        state.RecordTurn(new ConversationTurn(
            DateTimeOffset.UtcNow,
            normalized.Text,
            resolvedIntentId,
            outcome,
            resolvedScore));

        TrackMetrics(outcome, ambiguity.IsAmbiguous);

        return new InterpretationResult
        {
            Input = input ?? string.Empty,
            NormalizedText = normalized.Text,
            Outcome = outcome,
            IntentId = resolvedIntentId,
            IntentName = resolvedIntent?.Name ?? top?.Intent.Name,
            Score = resolvedScore,
            Confidence = turn?.Confidence ?? confidence,
            Candidates = ranked.Take(Options.MaxCandidates).Select(ToCandidate).ToList(),
            Slots = turn?.Slots ?? new Dictionary<string, SlotValue>(),
            Entities = entities,
            Language = language,
            Turn = turn,
            Plan = plan,
            Explanation = BuildExplanation(ranked, language, learnedIntentId),
            Diagnostics = _diagnostics.TakeLast(5).ToList()
        };
    }

    private List<CandidateScore> Rank(
        NormalizedText normalized,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        LanguageSignals language,
        SessionState state)
    {
        var recent = state.RecentIntents;
        var scores = new List<CandidateScore>();

        foreach (var intent in Intents.Where(i => i.Enabled))
        {
            var score = _scorer.Score(intent, tokens, entities, language, recent);
            if (score.Score > 0) scores.Add(score);
        }

        return scores
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Intent.Id, StringComparer.Ordinal)
            .ToList();
    }

    private DialogueTurn HandleRawAnswer(SessionState state, IReadOnlyList<Token> tokens)
    {
        var answer = string.Join(' ', tokens.Where(t => t.IsWord || t.IsNumber).Select(t => t.Text));
        return new DialogueTurn(
            DialogueAction.AskForSlot,
            state.PendingIntentId,
            state.PendingPrompt,
            state.MissingQueue.Count > 0 ? state.MissingQueue[0] : null,
            Array.Empty<IntentCandidate>(),
            state.Slots.ToDictionary(
                kv => kv.Key,
                kv => new SlotValue(kv.Key, SlotType.Text, kv.Value, kv.Value, true, null),
                StringComparer.OrdinalIgnoreCase),
            true,
            ConfidenceAssessment.None("no intent matched"));
    }

    private InterpretationOutcome DetermineOutcome(
        CandidateScore? top,
        ConfidenceAssessment confidence,
        AmbiguityResolution ambiguity,
        LanguageSignals language,
        DialogueTurn? turn)
    {
        // The dialogue manager's verdict comes FIRST. It has already had the
        // chance to reject a negated utterance, so a negated command that also
        // ties two intents must read as Rejected — not NeedsDisambiguation.
        // Ambiguity is only a question to ask when the turn itself did not
        // already decide the outcome.
        if (turn?.Action == DialogueAction.Rejected) return InterpretationOutcome.Rejected;

        if (turn?.Action == DialogueAction.AskForSlot) return InterpretationOutcome.NeedsClarification;

        if (turn?.Action == DialogueAction.Disambiguate) return InterpretationOutcome.NeedsDisambiguation;

        if (ambiguity.IsAmbiguous) return InterpretationOutcome.NeedsDisambiguation;

        // A completed turn is ready when the SESSION holds every required slot
        // AND the utterance is an actionable command. This must be checked
        // BEFORE the candidate guard: a slot answer like "notepad" matches no
        // intent on its own, yet it completes the request.
        if (turn?.Action == DialogueAction.Execute && turn.IntentId is not null)
        {
            var actionable = !Options.RequireCommandForPlanning
                             || language.IsCommand
                             || language.Kind == UtteranceKind.Unknown;

            if (actionable)
            {
                var intent = FindIntent(turn.IntentId);
                var complete = intent is null || intent.RequiredSlots.All(s => turn.Slots.ContainsKey(s.Name));
                if (complete) return InterpretationOutcome.ReadyForPlanning;
            }

            return InterpretationOutcome.Recognized;
        }

        if (top is null || confidence.Level == ConfidenceLevel.None)
            return InterpretationOutcome.Unknown;

        if (language.IsNegated) return InterpretationOutcome.Rejected;

        if (Options.RequireCommandForPlanning && !language.IsCommand && language.Kind != UtteranceKind.Unknown)
            return InterpretationOutcome.Recognized;

        return InterpretationOutcome.Recognized;
    }

    private IntentDefinition? FindIntent(string id) =>
        Intents.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));

    private static IntentCandidate ToCandidate(CandidateScore score) =>
        new(score.Intent.Id, score.Intent.Name, score.Score, score.Evidence, score.MissingSlots);

    private string BuildExplanation(IReadOnlyList<CandidateScore> ranked, LanguageSignals language, string? learned)
    {
        if (ranked.Count == 0) return "no intent matched";

        var top = ranked[0];
        var parts = new List<string> { $"best={top.Intent.Id} ({top.Score:0.00})" };
        parts.AddRange(top.Evidence.Select(e => e.ToString()));

        if (language.IsNegated) parts.Add("negated");
        if (language.IsQuestion) parts.Add("question");
        if (learned is not null) parts.Add($"approved learning suggests {learned}");

        return string.Join("; ", parts);
    }

    private void TrackMetrics(InterpretationOutcome outcome, bool ambiguous)
    {
        lock (_gate)
        {
            _interpretations++;
            if (outcome == InterpretationOutcome.Rejected) _rejected++;
            if (ambiguous) _ambiguous++;
        }
    }

    private void Log(string category, string message)
    {
        lock (_gate)
        {
            _diagnostics.Add(new DiagnosticEvent(DateTimeOffset.UtcNow, category, message));
            if (_diagnostics.Count > 200) _diagnostics.RemoveAt(0);
        }
    }
}
