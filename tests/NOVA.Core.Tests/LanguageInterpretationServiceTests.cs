using CIE.Core.Samples;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Language;
using NOVA.Contracts.Settings;
using NOVA.Core.Activity;
using NOVA.Core.Language;
using NOVA.Core.Settings;
using NOVA.Language;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class LanguageInterpretationServiceTests : IDisposable
{
    private const string AmbiguousConfiguration = """
        {
          "intents": [
            {
              "id": "demo.first",
              "name": "Tune first",
              "patterns": ["tune radio", "alpha"],
              "examples": ["tune radio"],
              "steps": [{ "action": "demo.first.run" }]
            },
            {
              "id": "demo.second",
              "name": "Tune second",
              "patterns": ["tune radio", "beta"],
              "examples": ["tune radio"],
              "steps": [{ "action": "demo.second.run" }]
            }
          ]
        }
        """;

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _logPath;
    private readonly string _settingsDirectory;

    public LanguageInterpretationServiceTests()
    {
        _logPath = Path.Combine(_directory, "activity.jsonl");
        _settingsDirectory = Path.Combine(_directory, "settings");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private async Task<(LanguageInterpretationService Coordinator, ActivityService Activity, CieLanguageService Language)>
        CreateIntegrationAsync(TimeSpan? timeout = null)
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings);
        var language = new CieLanguageService(DemoDomain.Create());
        var coordinator = new LanguageInterpretationService(language, activity, timeout);
        return (coordinator, activity, language);
    }

    private async Task<(LanguageInterpretationService Coordinator, ActivityService Activity, FakeLanguageService Language)>
        CreateFakeAsync(TimeSpan timeout)
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings);
        var language = new FakeLanguageService();
        var coordinator = new LanguageInterpretationService(language, activity, timeout);
        return (coordinator, activity, language);
    }

    [Fact]
    public async Task Successful_interpretation_audits_without_storing_raw_input()
    {
        var (coordinator, activity, _) = await CreateIntegrationAsync();

        var result = await coordinator.InterpretAsync("open notepad password=hunter2-secret");

        Assert.True(result.Success);
        Assert.Equal(LanguageInteractionStatus.Succeeded, result.Status);
        Assert.False(result.SessionReset);
        Assert.NotNull(result.Envelope);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, result.Envelope!.Outcome);
        Assert.Equal("application.open", result.Envelope.IntentId);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        var record = Assert.Single(page.Items);
        Assert.Equal("language.interpret", record.Action);
        Assert.Equal(ActivityStatus.Succeeded, record.Status);
        Assert.Equal(result.Envelope.CorrelationId, record.CorrelationId);
        Assert.Equal("ReadyForPlanning", record.Metadata!["outcome"]);
        Assert.Equal("application.open", record.Metadata["intentId"]);
        Assert.True(record.DurationMs >= 0);

        var raw = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("notepad", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hunter2", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deterministic_disambiguation_works_end_to_end_and_is_audited()
    {
        var (coordinator, activity, language) = await CreateIntegrationAsync();
        var load = language.LoadIntentConfiguration(AmbiguousConfiguration);
        Assert.True(load.Success);

        var ambiguous = await coordinator.InterpretAsync("tune radio");

        Assert.True(ambiguous.Success);
        Assert.Equal(LanguageOutcome.NeedsDisambiguation, ambiguous.Envelope!.Outcome);
        Assert.Null(ambiguous.Envelope.ProposedPlan);
        var prompt = Assert.IsType<DialoguePrompt>(ambiguous.Envelope.Prompt);
        Assert.Equal(2, prompt.Options.Count);

        var chosen = await coordinator.InterpretAsync("alpha");

        Assert.True(chosen.Success);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, chosen.Envelope!.Outcome);
        Assert.Equal("demo.first", chosen.Envelope.IntentId);
        Assert.Equal(ambiguous.Envelope.SessionId, chosen.Envelope.SessionId);
        Assert.Equal("demo.first.run", Assert.Single(Assert.IsType<PlanProposal>(chosen.Envelope.ProposedPlan).Steps).CapabilityId);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Items.Select(item => item.EventId).Distinct().Count());
        Assert.All(page.Items, item =>
        {
            Assert.Equal("language.interpret", item.Action);
            Assert.Equal(ActivityStatus.Succeeded, item.Status);
        });
        Assert.Equal(
            ["ReadyForPlanning", "NeedsDisambiguation"],
            page.Items.Select(item => item.Metadata!["outcome"]).ToArray());
        Assert.Equal("demo.first", page.Items[0].Metadata!["intentId"]);

        var raw = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("tune radio", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alpha", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("beta", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Reset_session_clears_a_pending_clarification()
    {
        var (coordinator, _, _) = await CreateIntegrationAsync();

        var asking = await coordinator.InterpretAsync("open an application");
        Assert.True(asking.Success);
        Assert.Equal(LanguageOutcome.NeedsClarification, asking.Envelope!.Outcome);

        await coordinator.ResetSessionAsync();

        var afterReset = await coordinator.InterpretAsync("notepad");

        Assert.True(afterReset.Success);
        Assert.NotEqual(LanguageOutcome.ReadyForPlanning, afterReset.Envelope!.Outcome);
        Assert.NotEqual(asking.Envelope.SessionId, afterReset.Envelope.SessionId);
        Assert.Null(afterReset.Envelope.ProposedPlan);
    }

    [Fact]
    public async Task Concurrent_requests_are_serialized_and_all_audited()
    {
        var (coordinator, activity, _) = await CreateIntegrationAsync();

        var results = await Task.WhenAll(
            Enumerable.Range(0, 16).Select(_ => coordinator.InterpretAsync("open notepad")));

        Assert.All(results, result =>
        {
            Assert.True(result.Success);
            Assert.Equal(LanguageOutcome.ReadyForPlanning, result.Envelope!.Outcome);
        });
        Assert.Equal(16, results.Select(result => result.Envelope!.CorrelationId).Distinct().Count());

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 100, Category: "language"));
        Assert.Equal(16, page.TotalCount);
        Assert.Equal(16, page.Items.Select(item => item.EventId).Distinct().Count());
    }

    [Fact]
    public async Task Input_too_long_is_rejected_without_calling_the_engine_or_logging_content()
    {
        var (coordinator, activity, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        var input = new string('s', LanguageInterpretationService.MaxInputLength + 1);

        var result = await coordinator.InterpretAsync(input);

        Assert.False(result.Success);
        Assert.Equal(LanguageInteractionStatus.InvalidInput, result.Status);
        Assert.Null(result.Envelope);
        Assert.False(result.SessionReset);
        Assert.Equal(0, language.CreateSessionCalls);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        var record = Assert.Single(page.Items);
        Assert.Equal(ActivityStatus.Denied, record.Status);
        Assert.Equal("inputTooLong", record.Metadata!["reason"]);
        Assert.Equal(input.Length.ToString(), record.Metadata["inputLength"]);
        var raw = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain(input, raw);
    }

    [Fact]
    public async Task Timeout_returns_a_typed_result_and_recycles_the_session()
    {
        var (coordinator, activity, language) = await CreateFakeAsync(TimeSpan.FromMilliseconds(60));
        using var release = new ManualResetEventSlim(false);
        var firstStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstFinished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? firstSessionId = null;
        var calls = 0;

        language.Handler = (session, input) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstSessionId = session.Id;
                firstStarted.TrySetResult(true);
                release.Wait(TimeSpan.FromSeconds(5));
                firstFinished.TrySetResult(true);
                return FakeLanguageService.Envelope(session, input);
            }

            return FakeLanguageService.Envelope(session, input);
        };

        var timedOut = await coordinator.InterpretAsync("blocked request");

        Assert.False(timedOut.Success);
        Assert.Equal(LanguageInteractionStatus.TimedOut, timedOut.Status);
        Assert.Null(timedOut.Envelope);
        Assert.True(timedOut.SessionReset);
        Assert.NotNull(firstSessionId);
        Assert.True(await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(2)));

        release.Set();
        await firstFinished.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitForAsync(() => language.ClosedSessions.Contains(firstSessionId!));
        Assert.Contains(firstSessionId!, language.ClosedSessions);

        var recovered = await coordinator.InterpretAsync("next request");

        Assert.True(recovered.Success);
        Assert.False(recovered.SessionReset);
        Assert.NotEqual(firstSessionId, recovered.Envelope!.SessionId);
        Assert.Equal(2, language.CreateSessionCalls);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(ActivityStatus.Failed, page.Items[1].Status);
        Assert.Equal("timeout", page.Items[1].Metadata!["reason"]);
        Assert.Equal(ActivityStatus.Succeeded, page.Items[0].Status);
        var raw = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("blocked request", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("next request", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Adapter_failure_returns_a_safe_message_and_recovers_with_a_new_session()
    {
        var (coordinator, activity, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        var calls = 0;
        language.Handler = (session, input) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new InvalidOperationException("secret-input-should-not-leak");
            }

            return FakeLanguageService.Envelope(session, input);
        };

        var failed = await coordinator.InterpretAsync("sensitive request text");

        Assert.False(failed.Success);
        Assert.Equal(LanguageInteractionStatus.Failed, failed.Status);
        Assert.Null(failed.Envelope);
        Assert.True(failed.SessionReset);
        Assert.DoesNotContain("secret-input", failed.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sensitive request", failed.Message!, StringComparison.OrdinalIgnoreCase);

        var recovered = await coordinator.InterpretAsync("open notepad");

        Assert.True(recovered.Success);
        Assert.False(recovered.SessionReset);
        Assert.Equal(2, language.CreateSessionCalls);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(ActivityStatus.Failed, page.Items[1].Status);
        Assert.Equal("InvalidOperationException", page.Items[1].Metadata!["errorType"]);
        Assert.DoesNotContain("secret-input", await File.ReadAllTextAsync(_logPath), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sensitive request", await File.ReadAllTextAsync(_logPath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancellation_returns_cancelled_and_does_not_create_a_session_when_already_cancelled()
    {
        var (coordinator, activity, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await coordinator.InterpretAsync("open notepad", cts.Token);

        Assert.False(result.Success);
        Assert.Equal(LanguageInteractionStatus.Cancelled, result.Status);
        Assert.Null(result.Envelope);
        Assert.False(result.SessionReset);
        Assert.Equal(0, language.CreateSessionCalls);
        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(ActivityStatus.Cancelled, Assert.Single(page.Items).Status);
        Assert.DoesNotContain("open notepad", await File.ReadAllTextAsync(_logPath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Mid_flight_cancellation_recycles_the_session()
    {
        var (coordinator, _, language) = await CreateFakeAsync(TimeSpan.FromSeconds(5));
        using var release = new ManualResetEventSlim(false);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? sessionId = null;
        language.Handler = (session, input) =>
        {
            sessionId = session.Id;
            started.TrySetResult(true);
            release.Wait(TimeSpan.FromSeconds(5));
            finished.TrySetResult(true);
            return FakeLanguageService.Envelope(session, input);
        };

        using var cts = new CancellationTokenSource();
        var pending = coordinator.InterpretAsync("slow request", cts.Token);
        Assert.True(await started.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        cts.Cancel();

        var result = await pending;

        Assert.False(result.Success);
        Assert.Equal(LanguageInteractionStatus.Cancelled, result.Status);
        Assert.True(result.SessionReset);
        release.Set();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitForAsync(() => language.ClosedSessions.Contains(sessionId!));
        Assert.Contains(sessionId!, language.ClosedSessions);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
    }
}

internal sealed class FakeLanguageService : ILanguageService
{
    private readonly Dictionary<string, FakeLanguageSession> _sessions = new(StringComparer.Ordinal);
    private int _nextSession;

    public int CreateSessionCalls { get; private set; }

    public List<string> ClosedSessions { get; } = [];

    public Func<FakeLanguageSession, string, InterpretationEnvelope> Handler { get; set; } =
        (session, input) => Envelope(session, input);

    public static InterpretationEnvelope Envelope(FakeLanguageSession session, string input) => new()
    {
        SessionId = session.Id,
        CorrelationId = Guid.NewGuid().ToString("N"),
        Input = input,
        NormalizedText = input.ToLowerInvariant(),
        Outcome = LanguageOutcome.Unknown
    };

    public ILanguageSession CreateSession()
    {
        CreateSessionCalls++;
        var session = new FakeLanguageSession($"fake-session-{++_nextSession}");
        _sessions[session.Id] = session;
        return session;
    }

    public InterpretationEnvelope Interpret(ILanguageSession session, string input, CancellationToken cancellationToken = default)
    {
        var owned = RequireOwned(session);
        cancellationToken.ThrowIfCancellationRequested();
        return Handler(owned, input);
    }

    public IntentConfigurationResult LoadIntentConfiguration(string json) =>
        new(true, Array.Empty<IntentConfigurationIssue>());

    public IntentConfigurationResult LoadIntentConfigurationFile(string filePath) =>
        new(true, Array.Empty<IntentConfigurationIssue>());

    public void CloseSession(ILanguageSession session)
    {
        var owned = RequireOwned(session);
        _sessions.Remove(owned.Id);
        owned.Closed = true;
        ClosedSessions.Add(owned.Id);
    }

    private FakeLanguageSession RequireOwned(ILanguageSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is FakeLanguageSession candidate
            && _sessions.TryGetValue(candidate.Id, out var current)
            && ReferenceEquals(current, candidate)
            && !candidate.Closed)
        {
            return candidate;
        }

        throw new ForeignLanguageSessionException(session.Id ?? string.Empty, "Session is not owned or is closed.");
    }
}

internal sealed class FakeLanguageSession(string id) : ILanguageSession
{
    public string Id { get; } = id;

    public bool HasPendingQuestion { get; set; }

    public bool Closed { get; set; }

    public void Reset() => HasPendingQuestion = false;

    public void Cancel() => HasPendingQuestion = false;
}
