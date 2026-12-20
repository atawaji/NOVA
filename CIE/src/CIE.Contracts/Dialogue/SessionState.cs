
namespace CIE.Contracts;

public enum DialogueState
{
    Idle,
    AwaitingSlot,
    AwaitingDisambiguation,
    AwaitingCorrection,
    ReadyForPlanning,
    Cancelled
}

public sealed record ConversationTurn(
    DateTimeOffset At,
    string Input,
    string? IntentId,
    InterpretationOutcome Outcome,
    double Score);

/// <summary>
/// All mutable conversation state. One instance per session — never shared
/// between sessions, never held by the engine.
/// </summary>
public sealed class SessionState
{
    private readonly List<ConversationTurn> _history = new();
    private readonly List<string> _recentIntents = new();
    private readonly Dictionary<string, string> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, object?> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _missingQueue = new();
    private readonly List<CandidateScoreRef> _ambiguityCandidates = new();

    public SessionState(string id, int contextRetention)
    {
        Id = id;
        ContextRetention = contextRetention;
        CreatedAt = DateTimeOffset.UtcNow;
        LastActivityAt = CreatedAt;
    }

    public string Id { get; }

    public int ContextRetention { get; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset LastActivityAt { get; private set; }

    public DialogueState State { get; set; } = DialogueState.Idle;

    public string? CurrentIntentId { get; set; }

    public string? PreviousIntentId { get; set; }

    public string? PendingIntentId { get; set; }

    public string? PendingPrompt { get; set; }

    /// <summary>
    /// The assessment of the turn that asked for a slot. A follow-up answer
    /// carries no intent evidence of its own, so the completed turn reports the
    /// confidence that was earned when the intent was recognised — never a
    /// hardcoded "high".
    /// </summary>
    public ConfidenceAssessment? PendingConfidence { get; set; }

    public IReadOnlyList<string> MissingQueue => _missingQueue;

    public IReadOnlyDictionary<string, string> Slots => _slots;

    public IReadOnlyList<ConversationTurn> History => _history;

    public IReadOnlyList<string> RecentIntents => _recentIntents;

    public IReadOnlyDictionary<string, object?> Variables => _variables;

    public IReadOnlyList<CandidateScoreRef> AmbiguityCandidates => _ambiguityCandidates;

    public bool HasPendingQuestion => State is DialogueState.AwaitingSlot or DialogueState.AwaitingDisambiguation;

    public void Touch() => LastActivityAt = DateTimeOffset.UtcNow;

    public void RecordTurn(ConversationTurn turn)
    {
        _history.Add(turn);
        Touch();

        if (turn.IntentId is null) return;
        _recentIntents.Insert(0, turn.IntentId);
        while (_recentIntents.Count > ContextRetention) _recentIntents.RemoveAt(_recentIntents.Count - 1);
    }

    public void SetSlot(string name, string value) => _slots[name] = value;

    public void RemoveSlot(string name) => _slots.Remove(name);

    public void ClearSlots() => _slots.Clear();

    public void SetVariable(string key, object? value) => _variables[key] = value;

    public void SetMissingQueue(IEnumerable<string> slots)
    {
        _missingQueue.Clear();
        _missingQueue.AddRange(slots);
    }

    public void DequeueMissing() => _missingQueue.RemoveAt(0);

    public void SetAmbiguityCandidates(IEnumerable<CandidateScoreRef> candidates)
    {
        _ambiguityCandidates.Clear();
        _ambiguityCandidates.AddRange(candidates);
    }

    public void ClearAmbiguity() => _ambiguityCandidates.Clear();

    public void Reset()
    {
        State = DialogueState.Idle;
        CurrentIntentId = null;
        PreviousIntentId = null;
        PendingIntentId = null;
        PendingPrompt = null;
        PendingConfidence = null;
        _missingQueue.Clear();
        _slots.Clear();
        _ambiguityCandidates.Clear();
        _recentIntents.Clear();
        _history.Clear();
        _variables.Clear();
        Touch();
    }
}

/// <summary>Lightweight reference to a candidate kept for next-turn disambiguation.</summary>
public sealed record CandidateScoreRef(string IntentId, string Name, double Score);
