using CIE.Contracts;
using CIE.Core.Engine;
using CIE.Core.Samples;
using Xunit;

namespace CIE.Concurrency.Tests;

/// <summary>
/// The release blocker from the plan: two conversations must never share
/// dialogue state, even when they run at the same time on one engine.
/// </summary>
public sealed class ConcurrencyTests
{
    [Fact]
    public void Many_sessions_interpret_concurrently_without_interference()
    {
        var engine = DemoDomain.Create();
        var results = new InterpretationResult[64];

        Parallel.For(0, results.Length, i =>
        {
            var session = engine.CreateSession($"session-{i}");
            results[i] = engine.Interpret("open notepad", session);
        });

        Assert.All(results, r => Assert.Equal("application.open", r.IntentId));
        Assert.All(results, r => Assert.Equal(InterpretationOutcome.ReadyForPlanning, r.Outcome));
    }

    [Fact]
    public void Pending_questions_never_leak_between_concurrent_sessions()
    {
        var engine = DemoDomain.Create();
        var first = engine.CreateSession("a");
        var second = engine.CreateSession("b");

        // "application.open" needs the application slot: session A is left waiting.
        var pending = engine.Interpret("open an application", first);
        Assert.Equal(InterpretationOutcome.NeedsClarification, pending.Outcome);

        // Session B must be completely unaffected by A's pending question.
        var other = engine.Interpret("open notepad", second);
        Assert.Equal(InterpretationOutcome.ReadyForPlanning, other.Outcome);
        Assert.False(second.HasPendingQuestion);
        Assert.True(first.HasPendingQuestion);
    }

    [Fact]
    public void Concurrent_sessions_each_keep_their_own_history()
    {
        var engine = DemoDomain.Create();
        var sessions = Enumerable.Range(0, 8).Select(i => engine.CreateSession($"s{i}")).ToArray();

        foreach (var session in sessions)
            engine.Interpret("open notepad", session);

        Parallel.ForEach(sessions, session => engine.Interpret("close notepad", session));

        Assert.All(sessions, s => Assert.Equal(2, s.History.Count));
    }

    [Fact]
    public void A_session_cannot_be_reused_by_a_second_engine()
    {
        var first = DemoDomain.Create();
        var second = DemoDomain.Create();
        var session = first.CreateSession();

        Assert.Throws<ArgumentException>(() => second.Interpret("open notepad", session));
    }
}
