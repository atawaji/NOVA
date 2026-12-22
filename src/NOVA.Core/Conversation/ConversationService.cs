using NOVA.Contracts.Conversation;
using NOVA.Contracts.Language;
using NOVA.Core.Language;

namespace NOVA.Core.Conversation;

/// <summary>
/// Application service for the text-first Assistant conversation surface. It
/// coordinates <see cref="LanguageInterpretationService"/> turns, composes
/// distinct text replies and declarative proposed-operation cards from
/// interpretation envelopes, reports progress stages and maintains a bounded,
/// session-scoped, in-memory conversation history. History is never written to
/// durable storage (F16 owns user-approved durable memory) and is cleared when
/// the session is reset, recycled or expires. It never executes an operation.
/// </summary>
public sealed class ConversationService : IDisposable
{
    /// <summary>Default maximum number of history entries retained for the active session.</summary>
    public const int DefaultMaxEntries = 200;

    private readonly LanguageInterpretationService _language;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly List<ConversationEntry> _entries = [];
    private long _nextSequence = 1;
    private string? _sessionId;
    private bool _hasPendingQuestion;
    private bool _disposed;

    /// <summary>Creates a conversation service over the application language coordinator.</summary>
    /// <param name="language">Language coordinator that owns the CIE session and interpreter.</param>
    /// <param name="timeProvider">Optional clock used for conversation entry timestamps.</param>
    /// <param name="maxEntries">Maximum history entries retained; defaults to <see cref="DefaultMaxEntries"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxEntries"/> is zero or negative.</exception>
    public ConversationService(
        LanguageInterpretationService language,
        TimeProvider? timeProvider = null,
        int maxEntries = DefaultMaxEntries)
    {
        ArgumentNullException.ThrowIfNull(language);
        if (maxEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries), "The history limit must be positive.");
        }

        _language = language;
        _timeProvider = timeProvider ?? TimeProvider.System;
        MaxEntries = maxEntries;
    }

    /// <summary>Maximum number of history entries retained for the active session.</summary>
    public int MaxEntries { get; }

    /// <summary>
    /// Returns an immutable snapshot of the active conversation history and
    /// pending-question state. The snapshot is in-memory only.
    /// </summary>
    /// <returns>The current conversation snapshot.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public ConversationSnapshot GetSnapshot()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync)
        {
            return CreateSnapshotLocked();
        }
    }

    /// <summary>
    /// Sends one request turn through the language coordinator, reports progress
    /// stages and appends the user message, plain assistant reply and any
    /// declarative proposed-operation card to the session history. Empty input is
    /// passed to the deterministic engine (which reports it as unknown); a null
    /// input is rejected. Failed, cancelled, timed-out or rejected-before-engine
    /// turns add no history entries, and any session recycle clears history.
    /// </summary>
    /// <param name="input">Untrusted user text; never executed and never written to activity logs.</param>
    /// <param name="progress">Optional progress receiver updated with preparing, interpreting and completed stages.</param>
    /// <param name="cancellationToken">Cancels waiting or the interpretation request.</param>
    /// <returns>The typed interaction result and updated history snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public Task<ConversationTurnResult> SendAsync(
        string input,
        IProgress<ConversationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        SendCoreAsync(input, isCorrection: false, progress, cancellationToken);

    /// <summary>
    /// Sends an explicit correction as a user message marked as a correction. It
    /// uses the language coordinator's correction path, which discards pending
    /// context before fresh interpretation, and never mutates durable vocabulary.
    /// </summary>
    /// <param name="input">Corrected untrusted user text.</param>
    /// <param name="progress">Optional progress receiver.</param>
    /// <param name="cancellationToken">Cancels waiting or the interpretation request.</param>
    /// <returns>The typed interaction result and updated history snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public Task<ConversationTurnResult> SendCorrectionAsync(
        string input,
        IProgress<ConversationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        SendCoreAsync(input, isCorrection: true, progress, cancellationToken);

    /// <summary>
    /// Explicitly abandons a pending clarification or disambiguation while keeping
    /// the session usable. A successful abandonment appends a neutral notice to the
    /// retained history; a session recycle or expiry clears history instead.
    /// </summary>
    /// <param name="progress">Optional progress receiver.</param>
    /// <param name="cancellationToken">Cancels waiting before any session state changes.</param>
    /// <returns>The typed session-control result and updated history snapshot.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public async Task<ConversationControlResult> AbandonPendingAsync(
        IProgress<ConversationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ReportProgress(progress, new ConversationProgress(
            ConversationProgressStage.Preparing,
            "Preparing to abandon the pending clarification..."));

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ReportProgress(progress, new ConversationProgress(
                ConversationProgressStage.Completed,
                "Clarification control cancelled."));
            return new ConversationControlResult(
                new LanguageSessionActionResult(
                    false,
                    LanguageSessionActionStatus.Cancelled,
                    "The request to abandon the clarification was cancelled."),
                GetSnapshot());
        }

        ConversationControlResult outcome;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ReportProgress(progress, new ConversationProgress(
                ConversationProgressStage.Interpreting,
                "Updating the conversation session..."));

            var action = await _language.AbandonPendingAsync(cancellationToken).ConfigureAwait(false);
            lock (_sync)
            {
                if (action.SessionReset || action.SessionExpired)
                {
                    ClearLocked();
                }
                else if (action.Status == LanguageSessionActionStatus.Abandoned)
                {
                    _hasPendingQuestion = false;
                    if (_sessionId is not null)
                    {
                        AppendLocked(
                            _sessionId,
                            correlationId: null,
                            ConversationEntryKind.Notice,
                            "The pending clarification was abandoned. The conversation session remains active.");
                    }
                }
                else if (action.Status == LanguageSessionActionStatus.NothingPending)
                {
                    _hasPendingQuestion = false;
                }

                outcome = new ConversationControlResult(action, CreateSnapshotLocked());
            }
        }
        finally
        {
            _gate.Release();
        }

        ReportProgress(progress, new ConversationProgress(
            ConversationProgressStage.Completed,
            outcome.Action.Success ? "Conversation control finished." : "Conversation control did not complete."));
        return outcome;
    }

    /// <summary>
    /// Resets the language session and clears the retained conversation history.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting before any session state changes.</param>
    /// <returns>An empty conversation snapshot after the reset.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public async Task<ConversationSnapshot> ResetAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _language.ResetSessionAsync(cancellationToken).ConfigureAwait(false);
            lock (_sync)
            {
                ClearLocked();
                return CreateSnapshotLocked();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_sync)
        {
            ClearLocked();
        }

        _gate.Dispose();
    }

    private async Task<ConversationTurnResult> SendCoreAsync(
        string input,
        bool isCorrection,
        IProgress<ConversationProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var started = _timeProvider.GetTimestamp();
        ReportProgress(progress, new ConversationProgress(
            ConversationProgressStage.Preparing,
            isCorrection ? "Preparing explicit correction..." : "Preparing request..."));

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ReportProgress(progress, new ConversationProgress(
                ConversationProgressStage.Completed,
                "Request cancelled."));
            return new ConversationTurnResult(
                new LanguageInteractionResult(
                    false,
                    LanguageInteractionStatus.Cancelled,
                    null,
                    "The interpretation request was cancelled.",
                    ElapsedMilliseconds(started),
                    SessionReset: false,
                    SessionExpired: false,
                    IsCorrection: isCorrection),
                GetSnapshot());
        }

        ConversationTurnResult turn;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ReportProgress(progress, new ConversationProgress(
                ConversationProgressStage.Interpreting,
                isCorrection
                    ? "Interpreting explicit correction in the conversation..."
                    : "Interpreting request in the conversation..."));

            var result = isCorrection
                ? await _language.InterpretCorrectionAsync(input, cancellationToken).ConfigureAwait(false)
                : await _language.InterpretAsync(input, cancellationToken).ConfigureAwait(false);

            lock (_sync)
            {
                if (result.Success && result.Envelope is not null)
                {
                    ApplySuccessLocked(result, input, isCorrection);
                }
                else if (result.SessionReset || result.SessionExpired)
                {
                    ClearLocked();
                }

                turn = new ConversationTurnResult(result, CreateSnapshotLocked());
            }
        }
        finally
        {
            _gate.Release();
        }

        var completedMessage = turn.Interaction.Status switch
        {
            LanguageInteractionStatus.Succeeded => "Reply added to the conversation history.",
            LanguageInteractionStatus.Cancelled => "Request cancelled.",
            LanguageInteractionStatus.TimedOut => "Request timed out; the session was reset.",
            LanguageInteractionStatus.InvalidInput => "Message was not sent.",
            _ => "No reply was added."
        };
        ReportProgress(progress, new ConversationProgress(
            ConversationProgressStage.Completed,
            completedMessage));
        return turn;
    }

    private void ApplySuccessLocked(
        LanguageInteractionResult result,
        string input,
        bool isCorrection)
    {
        var envelope = result.Envelope!;
        var sessionChanged = _sessionId is not null
            && !string.Equals(_sessionId, envelope.SessionId, StringComparison.Ordinal);

        if (sessionChanged || result.SessionExpired)
        {
            ClearLocked();
            if (result.SessionExpired)
            {
                _sessionId = envelope.SessionId;
                AppendLocked(
                    envelope.SessionId,
                    correlationId: envelope.CorrelationId,
                    ConversationEntryKind.Notice,
                    "The previous conversation context expired after inactivity. A new session started.");
            }
        }

        _sessionId = envelope.SessionId;
        AppendLocked(
            envelope.SessionId,
            correlationId: envelope.CorrelationId,
            ConversationEntryKind.UserMessage,
            input,
            isCorrection: isCorrection);

        AppendLocked(
            envelope.SessionId,
            correlationId: envelope.CorrelationId,
            ConversationEntryKind.AssistantReply,
            ConversationResponseBuilder.BuildAssistantReply(envelope),
            outcome: envelope.Outcome,
            move: envelope.Move);

        var actionCard = ConversationResponseBuilder.BuildActionCard(envelope);
        if (actionCard is not null)
        {
            AppendLocked(
                envelope.SessionId,
                correlationId: envelope.CorrelationId,
                ConversationEntryKind.ProposedOperation,
                text: null,
                actionCard: actionCard,
                outcome: envelope.Outcome,
                move: envelope.Move);
        }

        _hasPendingQuestion = envelope.Outcome is LanguageOutcome.NeedsClarification
            or LanguageOutcome.NeedsDisambiguation;
    }

    private void AppendLocked(
        string sessionId,
        string? correlationId,
        ConversationEntryKind kind,
        string? text,
        ConversationActionCard? actionCard = null,
        bool isCorrection = false,
        LanguageOutcome? outcome = null,
        DialogueMove? move = null)
    {
        var entry = new ConversationEntry(
            EntryId: Guid.NewGuid().ToString("N"),
            SessionId: sessionId,
            CorrelationId: correlationId,
            Sequence: _nextSequence++,
            TimestampUtc: _timeProvider.GetUtcNow(),
            Kind: kind,
            Text: text,
            ActionCard: actionCard,
            IsCorrection: isCorrection,
            Outcome: outcome,
            Move: move);
        _entries.Add(entry);

        while (_entries.Count > MaxEntries)
        {
            _entries.RemoveAt(0);
        }
    }

    private void ClearLocked()
    {
        _entries.Clear();
        _sessionId = null;
        _hasPendingQuestion = false;
    }

    private ConversationSnapshot CreateSnapshotLocked() =>
        new(
            _sessionId,
            _entries.ToArray(),
            _hasPendingQuestion,
            MaxEntries);

    private static void ReportProgress(
        IProgress<ConversationProgress>? progress,
        ConversationProgress update)
    {
        if (progress is null)
        {
            return;
        }

        try
        {
            progress.Report(update);
        }
        catch (Exception)
        {
            // Progress observers must never break a conversation turn.
        }
    }

    private long ElapsedMilliseconds(long started) =>
        (long)Math.Round(
            _timeProvider.GetElapsedTime(started).TotalMilliseconds,
            MidpointRounding.AwayFromZero);
}
