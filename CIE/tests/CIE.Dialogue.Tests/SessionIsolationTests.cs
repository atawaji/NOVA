using CIE.Contracts;
using CIE.Core.Samples;
using CIE.Core.Engine;
using CIE.Core.Sessions;
using Xunit;

namespace CIE.Dialogue.Tests;

/// <summary>
/// The release-blocker test from the rework plan: two sessions must never share
/// dialogue state.
/// </summary>
public class SessionIsolationTests
{
    [Fact]
    public void Sessions_do_not_share_pending_questions()
    {
        var engine = DemoDomain.Create();
        var a = engine.CreateSession("A");
        var b = engine.CreateSession("B");

        var openA = engine.Interpret("open an application", a);
        Assert.Equal(InterpretationOutcome.NeedsClarification, openA.Outcome);
        Assert.True(a.HasPendingQuestion);

        var findB = engine.Interpret("find a file", b);
        Assert.Equal(InterpretationOutcome.NeedsClarification, findB.Outcome);
        Assert.True(b.HasPendingQuestion);

        // Session A answers its own question.
        var answerA = engine.Interpret("notepad", a);
        Assert.Equal(InterpretationOutcome.ReadyForPlanning, answerA.Outcome);
        Assert.Equal("application.open", answerA.IntentId);
        Assert.Equal("notepad", answerA.Slots["application"].Normalized);
        Assert.False(a.HasPendingQuestion);

        // Session B is untouched and still waiting for its own slot.
        Assert.True(b.HasPendingQuestion);
        Assert.Equal("file.search", b.PendingIntentIdForTest());
    }

    [Fact]
    public void Sessions_have_independent_history()
    {
        var engine = DemoDomain.Create();
        var a = engine.CreateSession("A");
        var b = engine.CreateSession("B");

        engine.Interpret("open notepad", a);
        engine.Interpret("find a file", b);

        Assert.Single(a.History);
        Assert.Single(b.History);
        Assert.Equal("application.open", a.History[0].IntentId);
        Assert.Equal("file.search", b.History[0].IntentId);
    }

    [Fact]
    public void Many_sessions_can_run_concurrently()
    {
        var engine = DemoDomain.Create();
        var results = new System.Collections.Concurrent.ConcurrentBag<string>();

        Parallel.For(0, 40, i =>
        {
            var session = engine.CreateSession($"s{i}");
            var first = engine.Interpret("open an application", session);
            if (first.Outcome != InterpretationOutcome.NeedsClarification)
                results.Add($"bad-first-{i}");

            var second = engine.Interpret($"app{i}", session);
            if (second.Outcome != InterpretationOutcome.ReadyForPlanning)
                results.Add($"bad-second-{i}");

            if (second.Slots["application"].Normalized != $"app{i}")
                results.Add($"bad-slot-{i}");
        });

        Assert.Empty(results);
    }
}

internal static class SessionTestExtensions
{
    public static string? PendingIntentIdForTest(this IConversationSession session) =>
        session is ConversationSession concrete ? concrete.SessionState.PendingIntentId : null;
}
