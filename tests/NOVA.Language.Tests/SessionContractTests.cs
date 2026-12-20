using CIE.Core.Samples;
using NOVA.Contracts.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>Failure-path tests for the <see cref="ILanguageService"/> contract.</summary>
public sealed class SessionContractTests
{
    private static CieLanguageService NewService() => new(DemoDomain.Create());

    [Fact]
    public void Session_from_another_language_service_is_rejected()
    {
        var first = NewService();
        var second = NewService();
        var foreign = first.CreateSession();

        var ex = Assert.Throws<ForeignLanguageSessionException>(
            () => second.Interpret(foreign, "open notepad"));

        Assert.Equal(foreign.Id, ex.SessionId);
        Assert.Throws<ForeignLanguageSessionException>(() => second.CloseSession(foreign));
    }

    [Fact]
    public void Closed_session_cannot_be_used_again()
    {
        var service = NewService();
        var session = service.CreateSession();
        service.Interpret(session, "open notepad");

        service.CloseSession(session);

        var ex = Assert.Throws<ForeignLanguageSessionException>(
            () => service.Interpret(session, "open notepad"));
        Assert.Equal(session.Id, ex.SessionId);
    }

    [Fact]
    public void Closing_a_session_from_another_service_is_rejected()
    {
        var first = NewService();
        var second = NewService();
        var session = first.CreateSession();

        Assert.Throws<ForeignLanguageSessionException>(() => second.CloseSession(session));

        // The original owner can still use and close it.
        var envelope = first.Interpret(session, "open notepad");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
        first.CloseSession(session);
    }

    [Fact]
    public void Null_session_and_null_input_are_explicit_argument_errors()
    {
        var service = NewService();
        var session = service.CreateSession();

        Assert.Throws<ArgumentNullException>(() => service.Interpret(null!, "open notepad"));
        Assert.Throws<ArgumentNullException>(() => service.Interpret(session, null!));
        Assert.Throws<ArgumentNullException>(() => service.CloseSession(null!));
        Assert.Throws<ArgumentNullException>(() => service.LoadIntentConfiguration(null!));
        Assert.Throws<ArgumentException>(() => service.LoadIntentConfigurationFile("  "));
    }

    [Fact]
    public void Cancelled_token_throws_and_leaves_the_pending_question_untouched()
    {
        var service = NewService();
        var session = service.CreateSession();
        service.Interpret(session, "open an application");
        Assert.True(session.HasPendingQuestion);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => service.Interpret(session, "notepad", cts.Token));

        Assert.True(session.HasPendingQuestion);
    }

    [Fact]
    public void Placeholder_answer_is_refused_and_reasked_until_a_real_value_arrives()
    {
        var service = NewService();
        var session = service.CreateSession();

        var first = service.Interpret(session, "open an application");
        Assert.Equal(LanguageOutcome.NeedsClarification, first.Outcome);

        var refused = service.Interpret(session, "application");

        Assert.Equal(LanguageOutcome.NeedsClarification, refused.Outcome);
        Assert.Null(refused.ProposedPlan);
        Assert.True(session.HasPendingQuestion);
        Assert.NotNull(refused.Prompt);

        var completed = service.Interpret(session, "notepad");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, completed.Outcome);
        Assert.Equal("application.open", completed.IntentId);
    }
}
