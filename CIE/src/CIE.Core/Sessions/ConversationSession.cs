using CIE.Contracts;

namespace CIE.Core.Sessions;

/// <summary>
/// A concrete, isolated conversation. Exposes only read-only views of its
/// state so callers cannot corrupt a conversation from outside.
/// </summary>
public sealed class ConversationSession : IConversationSession
{
    internal ConversationSession(string id, SessionState state, Guid owner)
    {
        Id = id;
        SessionState = state;
        Owner = owner;
    }

    /// <summary>Identifies the engine that created this session.</summary>
    internal Guid Owner { get; }

    internal SessionState SessionState { get; }

    public string Id { get; }

    public DateTimeOffset CreatedAt => SessionState.CreatedAt;

    public DateTimeOffset LastActivityAt => SessionState.LastActivityAt;

    public bool HasPendingQuestion => SessionState.HasPendingQuestion;

    DialogueState IConversationSession.State => SessionState.State;

    public IReadOnlyList<ConversationTurn> History => SessionState.History;

    public IReadOnlyDictionary<string, object?> Variables => SessionState.Variables;

    public void SetVariable(string key, object? value) => SessionState.SetVariable(key, value);

    public void Reset() => SessionState.Reset();

    public void Cancel()
    {
        SessionState.Reset();
        SessionState.State = DialogueState.Cancelled;
    }

    public override string ToString() => $"session {Id} [{SessionState.State}]";
}
