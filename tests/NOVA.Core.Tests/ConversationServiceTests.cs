using CIE.Core.Samples;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Conversation;
using NOVA.Contracts.Language;
using NOVA.Core.Activity;
using NOVA.Core.Conversation;
using NOVA.Core.Language;
using NOVA.Core.Settings;
using NOVA.Language;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class ConversationServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _logPath;
    private readonly string _settingsDirectory;
    private readonly List<IDisposable> _disposables = [];

    public ConversationServiceTests()
    {
        _logPath = Path.Combine(_directory, "activity.jsonl");
        _settingsDirectory = Path.Combine(_directory, "settings");
    }

    public void Dispose()
    {
        for (var index = _disposables.Count - 1; index >= 0; index--)
        {
            _disposables[index].Dispose();
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Offline_ready_turn_creates_text_reply_and_distinct_action_card_with_progress()
    {
        var (conversation, _, activity, _) = await CreateIntegrationAsync();
        var progress = new RecordingProgress();

        var turn = await conversation.SendAsync("open notepad", progress);

        Assert.True(turn.Interaction.Success);
        Assert.Equal(LanguageInteractionStatus.Succeeded, turn.Interaction.Status);
        Assert.NotNull(turn.Interaction.Envelope);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, turn.Interaction.Envelope!.Outcome);

        var snapshot = turn.Snapshot;
        Assert.Equal(turn.Interaction.Envelope.SessionId, snapshot.SessionId);
        Assert.False(snapshot.HasPendingQuestion);
        Assert.Equal(3, snapshot.Entries.Count);

        var user = snapshot.Entries[0];
        Assert.Equal(ConversationEntryKind.UserMessage, user.Kind);
        Assert.Equal("open notepad", user.Text);
        Assert.Null(user.ActionCard);
        Assert.False(user.IsCorrection);
        Assert.NotNull(user.CorrelationId);

        var reply = snapshot.Entries[1];
        Assert.Equal(ConversationEntryKind.AssistantReply, reply.Kind);
        Assert.False(string.IsNullOrWhiteSpace(reply.Text));
        Assert.Null(reply.ActionCard);
        Assert.Contains("NOT been executed", reply.Text!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, reply.Outcome);
        Assert.Equal(DialogueMove.Execute, reply.Move);

        var proposal = snapshot.Entries[2];
        Assert.Equal(ConversationEntryKind.ProposedOperation, proposal.Kind);
        Assert.Null(proposal.Text);
        Assert.NotNull(proposal.ActionCard);
        var card = proposal.ActionCard!;
        Assert.Equal(PlanProposalStatus.Ready, card.Status);
        Assert.Equal("application.open", card.IntentId);
        var step = Assert.Single(card.Steps);
        Assert.Equal("application.launch", step.CapabilityId);
        Assert.Equal("notepad", step.Parameters["application"]);

        Assert.Equal([1L, 2L, 3L], snapshot.Entries.Select(entry => entry.Sequence).ToArray());
        Assert.All(snapshot.Entries, entry => Assert.Equal(snapshot.SessionId, entry.SessionId));
        Assert.Equal(3, snapshot.Entries.Select(entry => entry.EntryId).Distinct().Count());

        Assert.Equal(
            [ConversationProgressStage.Preparing, ConversationProgressStage.Interpreting, ConversationProgressStage.Completed],
            progress.Updates.Select(update => update.Stage).ToArray());
        Assert.Equal("Reply added to the conversation history.", progress.Updates[^1].Message);

        var activityPage = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(1, activityPage.TotalCount);
        var rawLog = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("open notepad", rawLog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("notepad", rawLog, StringComparison.OrdinalIgnoreCase);
        AssertNoConversationFileWasWritten();
    }

    [Fact]
    public async Task Clarification_turn_is_text_only_and_follow_up_resolves_in_same_session()
    {
        var (conversation, _, _, _) = await CreateIntegrationAsync();

        var asking = await conversation.SendAsync("open an application");

        Assert.True(asking.Interaction.Success);
        Assert.Equal(LanguageOutcome.NeedsClarification, asking.Interaction.Envelope!.Outcome);
        Assert.True(asking.Snapshot.HasPendingQuestion);
        Assert.Equal(2, asking.Snapshot.Entries.Count);
        var clarification = asking.Snapshot.Entries[1];
        Assert.Equal(ConversationEntryKind.AssistantReply, clarification.Kind);
        Assert.Null(clarification.ActionCard);
        Assert.Contains("Clarification needed", clarification.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No operation was proposed", clarification.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(asking.Snapshot.Entries, entry => entry.Kind == ConversationEntryKind.ProposedOperation);

        var followUp = await conversation.SendAsync("notepad");

        Assert.True(followUp.Interaction.Success);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, followUp.Interaction.Envelope!.Outcome);
        Assert.Equal(asking.Snapshot.SessionId, followUp.Snapshot.SessionId);
        Assert.False(followUp.Snapshot.HasPendingQuestion);
        Assert.Equal(5, followUp.Snapshot.Entries.Count);
        var cardEntry = Assert.Single(
            followUp.Snapshot.Entries,
            entry => entry.Kind == ConversationEntryKind.ProposedOperation);
        Assert.Equal("notepad", Assert.Single(cardEntry.ActionCard!.Steps).Parameters["application"]);
    }

    [Fact]
    public async Task Empty_whitespace_multiline_and_injection_like_text_stay_plain_replies()
    {
        var (conversation, _, _, _) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        var multiline = "  line one\r\nopen notepad & calc.exe | powershell  \r\nline three  ";

        var empty = await conversation.SendAsync(string.Empty);
        var multilineTurn = await conversation.SendAsync(multiline);

        Assert.True(empty.Interaction.Success);
        Assert.Equal(LanguageOutcome.Unknown, empty.Interaction.Envelope!.Outcome);
        Assert.Equal(string.Empty, empty.Snapshot.Entries[0].Text);
        Assert.DoesNotContain(empty.Snapshot.Entries, entry => entry.Kind == ConversationEntryKind.ProposedOperation);

        Assert.True(multilineTurn.Interaction.Success);
        Assert.Equal(multiline, multilineTurn.Snapshot.Entries[2].Text);
        Assert.Equal(ConversationEntryKind.AssistantReply, multilineTurn.Snapshot.Entries[3].Kind);
        Assert.Null(multilineTurn.Snapshot.Entries[3].ActionCard);
        Assert.DoesNotContain(multilineTurn.Snapshot.Entries, entry => entry.Kind == ConversationEntryKind.ProposedOperation);
        Assert.Equal(4, multilineTurn.Snapshot.Entries.Count);

        await Assert.ThrowsAsync<ArgumentNullException>(() => conversation.SendAsync(null!));
    }

    [Fact]
    public async Task Long_input_is_rejected_without_history_engine_session_or_content_in_activity()
    {
        var (conversation, _, activity, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        var input = new string('z', LanguageInterpretationService.MaxInputLength + 1);
        var progress = new RecordingProgress();

        var turn = await conversation.SendAsync(input, progress);

        Assert.False(turn.Interaction.Success);
        Assert.Equal(LanguageInteractionStatus.InvalidInput, turn.Interaction.Status);
        Assert.Null(turn.Interaction.Envelope);
        Assert.False(turn.Interaction.SessionReset);
        Assert.NotNull(turn.Interaction.Message);
        Assert.DoesNotContain(input, turn.Interaction.Message!, StringComparison.Ordinal);
        Assert.Empty(turn.Snapshot.Entries);
        Assert.Null(turn.Snapshot.SessionId);
        Assert.False(turn.Snapshot.HasPendingQuestion);
        Assert.Equal(0, language.CreateSessionCalls);
        Assert.Equal(ConversationProgressStage.Completed, progress.Updates[^1].Stage);
        Assert.Equal("Message was not sent.", progress.Updates[^1].Message);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        var record = Assert.Single(page.Items);
        Assert.Equal(ActivityStatus.Denied, record.Status);
        Assert.Equal("inputTooLong", record.Metadata!["reason"]);
        Assert.DoesNotContain(input, await File.ReadAllTextAsync(_logPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mid_flight_cancellation_clears_history_and_does_not_leak_input()
    {
        var (conversation, _, _, language) = await CreateFakeAsync(TimeSpan.FromSeconds(5));
        using var release = new ManualResetEventSlim(false);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? slowSessionId = null;
        var calls = 0;
        language.Handler = (session, input) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return FakeLanguageService.Envelope(session, input);
            }

            slowSessionId = session.Id;
            started.TrySetResult(true);
            release.Wait(TimeSpan.FromSeconds(5));
            finished.TrySetResult(true);
            return FakeLanguageService.Envelope(session, input);
        };

        var first = await conversation.SendAsync("first private message");
        Assert.Equal(2, first.Snapshot.Entries.Count);

        var progress = new RecordingProgress();
        using var cts = new CancellationTokenSource();
        var pending = conversation.SendAsync("slow secret message", progress, cts.Token);
        Assert.True(await started.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        cts.Cancel();

        var cancelled = await pending;

        Assert.False(cancelled.Interaction.Success);
        Assert.Equal(LanguageInteractionStatus.Cancelled, cancelled.Interaction.Status);
        Assert.True(cancelled.Interaction.SessionReset);
        Assert.Null(cancelled.Snapshot.SessionId);
        Assert.Empty(cancelled.Snapshot.Entries);
        Assert.False(cancelled.Snapshot.HasPendingQuestion);
        Assert.Equal(ConversationProgressStage.Completed, progress.Updates[^1].Stage);
        Assert.Equal("Request cancelled.", progress.Updates[^1].Message);

        release.Set();
        Assert.True(await finished.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        await WaitUntilAsync(() => language.ClosedSessions.Contains(slowSessionId!));
        Assert.Contains(slowSessionId!, language.ClosedSessions);

        var rawLog = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("first private message", rawLog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("slow secret message", rawLog, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pre_cancelled_turn_and_progress_failures_are_safe()
    {
        var (conversation, _, activity, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        var progress = new RecordingProgress();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var cancelled = await conversation.SendAsync("never sent", progress, cts.Token);

        Assert.False(cancelled.Interaction.Success);
        Assert.Equal(LanguageInteractionStatus.Cancelled, cancelled.Interaction.Status);
        Assert.False(cancelled.Interaction.SessionReset);
        Assert.Empty(cancelled.Snapshot.Entries);
        Assert.Equal(0, language.CreateSessionCalls);
        Assert.Equal("Request cancelled.", progress.Updates[^1].Message);
        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(0, page.TotalCount);

        var turn = await conversation.SendAsync("open notepad", new ThrowingProgress());
        Assert.True(turn.Interaction.Success);
        Assert.Equal(2, turn.Snapshot.Entries.Count);
        Assert.DoesNotContain(await File.ReadAllTextAsync(_logPath), "open notepad", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Adapter_failure_recycles_session_clears_history_and_recovers()
    {
        var (conversation, _, _, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        var calls = 0;
        language.Handler = (session, input) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                throw new InvalidOperationException("secret-conversation-failure");
            }

            return FakeLanguageService.Envelope(session, input);
        };

        var first = await conversation.SendAsync("remember this private turn");
        Assert.Equal(2, first.Snapshot.Entries.Count);
        Assert.NotNull(first.Snapshot.SessionId);

        var failed = await conversation.SendAsync("sensitive failing request");

        Assert.False(failed.Interaction.Success);
        Assert.Equal(LanguageInteractionStatus.Failed, failed.Interaction.Status);
        Assert.True(failed.Interaction.SessionReset);
        Assert.Null(failed.Snapshot.SessionId);
        Assert.Empty(failed.Snapshot.Entries);
        Assert.DoesNotContain("secret-conversation-failure", failed.Interaction.Message!, StringComparison.OrdinalIgnoreCase);

        var recovered = await conversation.SendAsync("fresh request");
        Assert.True(recovered.Interaction.Success);
        Assert.NotEqual(first.Snapshot.SessionId, recovered.Snapshot.SessionId);
        Assert.Equal(2, recovered.Snapshot.Entries.Count);
        Assert.DoesNotContain(recovered.Snapshot.Entries, entry => entry.Text?.Contains("private", StringComparison.OrdinalIgnoreCase) == true);
        Assert.Equal(2, language.CreateSessionCalls);

        var rawLog = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("sensitive failing request", rawLog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-conversation-failure", rawLog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("remember this private turn", rawLog, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Timeout_reports_progress_and_clears_history_before_recovery()
    {
        var (conversation, _, _, language) = await CreateFakeAsync(TimeSpan.FromMilliseconds(60));
        using var release = new ManualResetEventSlim(false);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        language.Handler = (session, input) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return FakeLanguageService.Envelope(session, input);
            }

            started.TrySetResult(true);
            release.Wait(TimeSpan.FromSeconds(5));
            finished.TrySetResult(true);
            return FakeLanguageService.Envelope(session, input);
        };

        var first = await conversation.SendAsync("first turn");
        Assert.Equal(2, first.Snapshot.Entries.Count);

        var progress = new RecordingProgress();
        var timedOut = await conversation.SendAsync("slow turn", progress);

        Assert.False(timedOut.Interaction.Success);
        Assert.Equal(LanguageInteractionStatus.TimedOut, timedOut.Interaction.Status);
        Assert.True(timedOut.Interaction.SessionReset);
        Assert.Null(timedOut.Snapshot.SessionId);
        Assert.Empty(timedOut.Snapshot.Entries);
        Assert.Equal("Request timed out; the session was reset.", progress.Updates[^1].Message);
        Assert.True(await started.Task.WaitAsync(TimeSpan.FromSeconds(2)));

        release.Set();
        Assert.True(await finished.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        await WaitUntilAsync(() => language.ClosedSessions.Count >= 1);

        var recovered = await conversation.SendAsync("after timeout");
        Assert.True(recovered.Interaction.Success);
        Assert.NotEqual(first.Snapshot.SessionId, recovered.Snapshot.SessionId);
        Assert.Equal(2, recovered.Snapshot.Entries.Count);
    }

    [Fact]
    public async Task History_is_bounded_monotonic_and_not_written_to_durable_files()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        var (conversation, _, _, _) = await CreateFakeAsync(
            TimeSpan.FromSeconds(1),
            timeProvider: clock,
            maxEntries: 3);

        await conversation.SendAsync("one");
        await conversation.SendAsync("two");
        var third = await conversation.SendAsync("three");

        Assert.Equal(3, third.Snapshot.MaxEntries);
        Assert.Equal(3, third.Snapshot.Entries.Count);
        Assert.Equal([4L, 5L, 6L], third.Snapshot.Entries.Select(entry => entry.Sequence).ToArray());
        Assert.Equal(3, third.Snapshot.Entries.Select(entry => entry.EntryId).Distinct().Count());
        Assert.Equal("three", third.Snapshot.Entries[1].Text);
        Assert.Equal(ConversationEntryKind.AssistantReply, third.Snapshot.Entries[2].Kind);
        Assert.DoesNotContain(third.Snapshot.Entries, entry => entry.Text?.Contains("one", StringComparison.Ordinal) == true);
        Assert.All(third.Snapshot.Entries, entry => Assert.Equal(clock.GetUtcNow(), entry.TimestampUtc));

        var reread = conversation.GetSnapshot();
        Assert.Equal(third.Snapshot.Entries.Select(entry => entry.Sequence), reread.Entries.Select(entry => entry.Sequence));
        Assert.NotSame(third.Snapshot.Entries, reread.Entries);
        Assert.False(third.Snapshot.HasPendingQuestion);

        AssertNoConversationFileWasWritten();
    }

    [Fact]
    public async Task Idle_expiry_clears_old_history_and_starts_new_session_with_notice()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
        var (conversation, _, _, _) = await CreateIntegrationAsync(
            idleTimeout: TimeSpan.FromMinutes(5),
            timeProvider: clock);

        var asking = await conversation.SendAsync("open an application");
        Assert.Equal(2, asking.Snapshot.Entries.Count);
        Assert.True(asking.Snapshot.HasPendingQuestion);
        var oldSession = asking.Snapshot.SessionId!;
        Assert.False(asking.Interaction.SessionExpired);

        clock.Advance(TimeSpan.FromMinutes(6));
        var expired = await conversation.SendAsync("open notepad");

        Assert.True(expired.Interaction.Success);
        Assert.True(expired.Interaction.SessionExpired);
        Assert.False(expired.Interaction.SessionReset);
        Assert.NotEqual(oldSession, expired.Snapshot.SessionId);
        Assert.False(expired.Snapshot.HasPendingQuestion);
        Assert.Equal(4, expired.Snapshot.Entries.Count);

        var notice = expired.Snapshot.Entries[0];
        Assert.Equal(ConversationEntryKind.Notice, notice.Kind);
        Assert.Equal(expired.Snapshot.SessionId, notice.SessionId);
        Assert.Contains("expired", notice.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(expired.Snapshot.Entries, entry => entry.SessionId == oldSession);
        Assert.DoesNotContain(expired.Snapshot.Entries, entry => entry.Text?.Contains("open an application", StringComparison.Ordinal) == true);
        Assert.Equal(ConversationEntryKind.ProposedOperation, expired.Snapshot.Entries[3].Kind);

        var rawLog = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("open an application", rawLog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("open notepad", rawLog, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Abandon_adds_notice_keeps_session_and_reset_clears_history()
    {
        var (conversation, _, _, _) = await CreateIntegrationAsync();

        var asking = await conversation.SendAsync("open an application");
        var sessionId = asking.Snapshot.SessionId!;
        Assert.True(asking.Snapshot.HasPendingQuestion);

        var progress = new RecordingProgress();
        var abandoned = await conversation.AbandonPendingAsync(progress);

        Assert.True(abandoned.Action.Success);
        Assert.Equal(LanguageSessionActionStatus.Abandoned, abandoned.Action.Status);
        Assert.Equal(sessionId, abandoned.Snapshot.SessionId);
        Assert.False(abandoned.Snapshot.HasPendingQuestion);
        Assert.Equal(3, abandoned.Snapshot.Entries.Count);
        var notice = abandoned.Snapshot.Entries[2];
        Assert.Equal(ConversationEntryKind.Notice, notice.Kind);
        Assert.Contains("abandoned", notice.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            [ConversationProgressStage.Preparing, ConversationProgressStage.Interpreting, ConversationProgressStage.Completed],
            progress.Updates.Select(update => update.Stage).ToArray());

        var nothing = await conversation.AbandonPendingAsync();
        Assert.True(nothing.Action.Success);
        Assert.Equal(LanguageSessionActionStatus.NothingPending, nothing.Action.Status);
        Assert.Equal(3, nothing.Snapshot.Entries.Count);

        var followUp = await conversation.SendAsync("find report.txt");
        Assert.True(followUp.Interaction.Success);
        Assert.Equal(sessionId, followUp.Snapshot.SessionId);
        Assert.Equal(6, followUp.Snapshot.Entries.Count);
        Assert.Equal(ConversationEntryKind.ProposedOperation, followUp.Snapshot.Entries[5].Kind);

        var reset = await conversation.ResetAsync();
        Assert.Null(reset.SessionId);
        Assert.Empty(reset.Entries);
        Assert.False(reset.HasPendingQuestion);

        var afterReset = await conversation.SendAsync("open notepad");
        Assert.True(afterReset.Interaction.Success);
        Assert.NotEqual(sessionId, afterReset.Snapshot.SessionId);
        Assert.Equal(3, afterReset.Snapshot.Entries.Count);
        Assert.DoesNotContain(afterReset.Snapshot.Entries, entry => entry.Text?.Contains("report.txt", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task Explicit_correction_marks_user_entry_and_discards_pending_context()
    {
        var (conversation, _, activity, _) = await CreateIntegrationAsync();

        var asking = await conversation.SendAsync("open an application");
        Assert.True(asking.Snapshot.HasPendingQuestion);
        var sessionId = asking.Snapshot.SessionId!;

        var corrected = await conversation.SendCorrectionAsync("open notepad");

        Assert.True(corrected.Interaction.Success);
        Assert.True(corrected.Interaction.IsCorrection);
        Assert.Equal(LanguageOutcome.ReadyForPlanning, corrected.Interaction.Envelope!.Outcome);
        Assert.Equal(sessionId, corrected.Snapshot.SessionId);
        Assert.False(corrected.Snapshot.HasPendingQuestion);
        Assert.Equal(5, corrected.Snapshot.Entries.Count);

        var correctionEntry = corrected.Snapshot.Entries[2];
        Assert.Equal(ConversationEntryKind.UserMessage, correctionEntry.Kind);
        Assert.True(correctionEntry.IsCorrection);
        Assert.Equal("open notepad", correctionEntry.Text);
        Assert.Equal(ConversationEntryKind.AssistantReply, corrected.Snapshot.Entries[3].Kind);
        Assert.Equal(ConversationEntryKind.ProposedOperation, corrected.Snapshot.Entries[4].Kind);
        Assert.Equal("notepad", Assert.Single(corrected.Snapshot.Entries[4].ActionCard!.Steps).Parameters["application"]);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        var correctionRecord = Assert.Single(page.Items, item => item.Action == "language.correct");
        Assert.Equal("true", correctionRecord.Metadata!["hadPendingQuestion"]);
        var rawLog = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("open an application", rawLog, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("open notepad", rawLog, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Recognized_disambiguated_and_rejected_outcomes_stay_text_only()
    {
        var (conversation, _, _, language) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        language.Handler = (session, input) => input switch
        {
            "recognized" => new InterpretationEnvelope
            {
                SessionId = session.Id,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Input = input,
                NormalizedText = input,
                Outcome = LanguageOutcome.Recognized,
                IntentId = "applications.open",
                IntentName = "Open Application",
                Move = DialogueMove.None
            },
            "disambiguate" => new InterpretationEnvelope
            {
                SessionId = session.Id,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Input = input,
                NormalizedText = input,
                Outcome = LanguageOutcome.NeedsDisambiguation,
                Move = DialogueMove.Disambiguate,
                Prompt = new DialoguePrompt(
                    "Which one did you mean?",
                    SlotName: null,
                    Options:
                    [
                        new PromptOption("applications.open", "Open Application"),
                        new PromptOption("files.open", "Open File")
                    ])
            },
            "rejected" => new InterpretationEnvelope
            {
                SessionId = session.Id,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Input = input,
                NormalizedText = input,
                Outcome = LanguageOutcome.Rejected,
                Explanation = "Negated commands are never planned."
            },
            _ => FakeLanguageService.Envelope(session, input)
        };

        var recognized = await conversation.SendAsync("recognized");
        Assert.True(recognized.Interaction.Success);
        Assert.False(recognized.Snapshot.HasPendingQuestion);
        Assert.Equal(2, recognized.Snapshot.Entries.Count);
        Assert.Contains("Open Application", recognized.Snapshot.Entries[1].Text, StringComparison.Ordinal);
        Assert.Contains("No operation was proposed", recognized.Snapshot.Entries[1].Text, StringComparison.Ordinal);
        Assert.Null(recognized.Snapshot.Entries[1].ActionCard);

        var disambiguated = await conversation.SendAsync("disambiguate");
        Assert.True(disambiguated.Interaction.Success);
        Assert.True(disambiguated.Snapshot.HasPendingQuestion);
        Assert.Equal(4, disambiguated.Snapshot.Entries.Count);
        Assert.Contains("Open Application", disambiguated.Snapshot.Entries[3].Text, StringComparison.Ordinal);
        Assert.Contains("Open File", disambiguated.Snapshot.Entries[3].Text, StringComparison.Ordinal);
        Assert.Contains("No operation was proposed", disambiguated.Snapshot.Entries[3].Text, StringComparison.Ordinal);
        Assert.Null(disambiguated.Snapshot.Entries[3].ActionCard);

        var rejected = await conversation.SendAsync("rejected");
        Assert.True(rejected.Interaction.Success);
        Assert.False(rejected.Snapshot.HasPendingQuestion);
        Assert.Equal(6, rejected.Snapshot.Entries.Count);
        Assert.Contains("Negated commands are never planned.", rejected.Snapshot.Entries[5].Text, StringComparison.Ordinal);
        Assert.Contains("No operation was proposed", rejected.Snapshot.Entries[5].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            rejected.Snapshot.Entries,
            entry => entry.Kind == ConversationEntryKind.ProposedOperation || entry.ActionCard is not null);
    }

    [Fact]
    public async Task Constructor_validates_limits_and_disposal_closes_service()
    {
        var (conversation, coordinator, _, _) = await CreateFakeAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(ConversationService.DefaultMaxEntries, conversation.MaxEntries);
        Assert.Throws<ArgumentNullException>(() => new ConversationService(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConversationService(coordinator, maxEntries: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConversationService(coordinator, maxEntries: -5));

        await conversation.SendAsync("open notepad");
        conversation.Dispose();
        conversation.Dispose();
        Assert.Throws<ObjectDisposedException>(() => conversation.GetSnapshot());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => conversation.SendAsync("after dispose"));
    }

    [Fact]
    public async Task Concurrent_turns_remain_serialized_and_history_sequences_stay_consistent()
    {
        var (conversation, _, activity, _) = await CreateIntegrationAsync();

        var turns = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => conversation.SendAsync("open notepad")));

        Assert.All(turns, turn =>
        {
            Assert.True(turn.Interaction.Success);
            Assert.True(turn.Snapshot.Entries.Count >= 3);
        });

        var snapshot = conversation.GetSnapshot();
        Assert.Equal(12, snapshot.Entries.Count);
        Assert.Equal(Enumerable.Range(1, 12).Select(value => (long)value), snapshot.Entries.Select(entry => entry.Sequence));
        Assert.Equal(4, snapshot.Entries.Count(entry => entry.Kind == ConversationEntryKind.UserMessage));
        Assert.Equal(4, snapshot.Entries.Count(entry => entry.Kind == ConversationEntryKind.AssistantReply));
        Assert.Equal(4, snapshot.Entries.Count(entry => entry.Kind == ConversationEntryKind.ProposedOperation));
        Assert.Equal(4, snapshot.Entries
            .Where(entry => entry.Kind == ConversationEntryKind.UserMessage)
            .Select(entry => entry.CorrelationId)
            .Distinct()
            .Count());
        Assert.Single(snapshot.Entries.Select(entry => entry.SessionId).Distinct());

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "language"));
        Assert.Equal(4, page.TotalCount);
    }

    private async Task<(ConversationService Conversation, LanguageInterpretationService Coordinator, ActivityService Activity, CieLanguageService Adapter)>
        CreateIntegrationAsync(
            TimeSpan? timeout = null,
            TimeSpan? idleTimeout = null,
            TimeProvider? timeProvider = null,
            int maxEntries = ConversationService.DefaultMaxEntries)
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings);
        var adapter = new CieLanguageService(DemoDomain.Create());
        var coordinator = new LanguageInterpretationService(adapter, activity, timeout, idleTimeout, timeProvider);
        _disposables.Add(coordinator);
        var conversation = new ConversationService(coordinator, timeProvider, maxEntries);
        _disposables.Add(conversation);
        return (conversation, coordinator, activity, adapter);
    }

    private async Task<(ConversationService Conversation, LanguageInterpretationService Coordinator, ActivityService Activity, FakeLanguageService Language)>
        CreateFakeAsync(
            TimeSpan timeout,
            TimeSpan? idleTimeout = null,
            TimeProvider? timeProvider = null,
            int maxEntries = ConversationService.DefaultMaxEntries)
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings);
        var language = new FakeLanguageService();
        var coordinator = new LanguageInterpretationService(language, activity, timeout, idleTimeout, timeProvider);
        _disposables.Add(coordinator);
        var conversation = new ConversationService(coordinator, timeProvider, maxEntries);
        _disposables.Add(conversation);
        return (conversation, coordinator, activity, language);
    }

    private void AssertNoConversationFileWasWritten()
    {
        if (!Directory.Exists(_directory))
        {
            return;
        }

        var fileNames = Directory
            .EnumerateFiles(_directory, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .ToArray();
        Assert.DoesNotContain(fileNames, name =>
            name is not null
            && (name.Contains("conversation", StringComparison.OrdinalIgnoreCase)
                || name.Contains("transcript", StringComparison.OrdinalIgnoreCase)
                || name.Contains("memory", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase)));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
    }

    private sealed class RecordingProgress : IProgress<ConversationProgress>
    {
        private readonly object _sync = new();
        private readonly List<ConversationProgress> _updates = [];

        public ConversationProgress[] Updates
        {
            get
            {
                lock (_sync)
                {
                    return _updates.ToArray();
                }
            }
        }

        public void Report(ConversationProgress value)
        {
            lock (_sync)
            {
                _updates.Add(value);
            }
        }
    }

    private sealed class ThrowingProgress : IProgress<ConversationProgress>
    {
        public void Report(ConversationProgress value) =>
            throw new InvalidOperationException("progress observer failure");
    }
}
