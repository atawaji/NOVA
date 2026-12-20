
namespace CIE.Contracts;

/// <summary>
/// Single public entry point of the engine. The engine owns shared, read-only
/// intent definitions and processing services; it owns no conversation state.
/// </summary>
public interface IIntentEngine
{
    EngineOptions Options { get; }

    IReadOnlyList<IntentDefinition> Intents { get; }

    IReadOnlyList<EntityTypeDefinition> EntityTypes { get; }

    ILearningStore Learning { get; }

    EngineDiagnosticsSnapshot Diagnostics { get; }

    /// <summary>Creates an isolated conversation. Sessions never share state.</summary>
    IConversationSession CreateSession();

    IConversationSession CreateSession(string sessionId);

    InterpretationResult Interpret(string input, IConversationSession session);

    InterpretationResult Interpret(string input, IConversationSession session, CancellationToken cancellationToken);

    void RegisterIntent(IntentDefinition definition);

    void RegisterEntityType(EntityTypeDefinition definition);

    void AddSynonyms(string canonical, VocabularyDomain domain, params string[] alternatives);
}

/// <summary>
/// A single, isolated conversation. All dialogue state (pending question,
/// collected slots, ambiguity candidates, history, context) lives here.
/// </summary>
public interface IConversationSession
{
    string Id { get; }

    DateTimeOffset CreatedAt { get; }

    DateTimeOffset LastActivityAt { get; }

    bool HasPendingQuestion { get; }

    DialogueState State { get; }

    IReadOnlyList<ConversationTurn> History { get; }

    IReadOnlyDictionary<string, object?> Variables { get; }

    void SetVariable(string key, object? value);

    void Reset();

    void Cancel();
}

public sealed class EngineOptions
{
    public ScoringProfile Scoring { get; init; } = ScoringProfile.Default;

    /// <summary>Below this score the interpretation is treated as Unknown.</summary>
    public double MinimumScore { get; init; } = 0.35;

    /// <summary>Two candidates closer than this are reported as ambiguous.</summary>
    public double AmbiguityMargin { get; init; } = 0.08;

    public TimeSpan SessionTimeout { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>How many recent intents the short-term context remembers.</summary>
    public int ContextRetention { get; init; } = 5;

    /// <summary>Only approved learned phrases may influence recognition.</summary>
    public bool UseApprovedLearning { get; init; } = true;

    public int MaxCandidates { get; init; } = 5;

    /// <summary>Questions and negated statements never become executable plans.</summary>
    public bool RequireCommandForPlanning { get; init; } = true;
}
