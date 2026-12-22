using System.Globalization;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Language;
using NOVA.Core.Activity;

namespace NOVA.Core.Language;

/// <summary>
/// Application-level coordination around <see cref="ILanguageService"/>. It owns
/// the active conversation session for the shell, applies bounded request timeout,
/// idle context expiry and cancellation policy, recycles a session after
/// timeout/cancellation/failure so the next request starts clean, and records
/// privacy-minimized activity events. It supports explicitly abandoning a pending
/// clarification and explicitly correcting a request without mutating durable
/// vocabulary (F17 owns approved learning). It never executes OS actions and never
/// logs raw utterance text.
/// </summary>
public sealed class LanguageInterpretationService : IDisposable
{
    /// <summary>Default maximum time allowed for one interpretation.</summary>
    public const int DefaultTimeoutMilliseconds = 5000;

    /// <summary>Default idle time after which conversation context expires.</summary>
    public const int DefaultIdleTimeoutMilliseconds = 300000;

    /// <summary>Maximum accepted input length in characters.</summary>
    public const int MaxInputLength = 8000;

    private readonly ILanguageService _language;
    private readonly IActivityService _activity;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ILanguageSession? _session;
    private DateTimeOffset _lastActivityUtc;
    private bool _disposed;

    /// <summary>Creates a language interpretation service.</summary>
    /// <param name="language">Deterministic language adapter that returns declarative envelopes only.</param>
    /// <param name="activity">Activity service used for privacy-safe audit events.</param>
    /// <param name="timeout">Optional interpretation timeout; defaults to <see cref="DefaultTimeoutMilliseconds"/>.</param>
    /// <param name="idleTimeout">Optional idle context expiry; defaults to <see cref="DefaultIdleTimeoutMilliseconds"/>.</param>
    /// <param name="timeProvider">Optional clock used for durations and idle context expiry.</param>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> or <paramref name="activity"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> or <paramref name="idleTimeout"/> is zero or negative.</exception>
    public LanguageInterpretationService(
        ILanguageService language,
        IActivityService activity,
        TimeSpan? timeout = null,
        TimeSpan? idleTimeout = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(activity);

        var effectiveTimeout = timeout ?? TimeSpan.FromMilliseconds(DefaultTimeoutMilliseconds);
        if (effectiveTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");
        }

        var effectiveIdleTimeout = idleTimeout ?? TimeSpan.FromMilliseconds(DefaultIdleTimeoutMilliseconds);
        if (effectiveIdleTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(idleTimeout), "Idle timeout must be positive.");
        }

        _language = language;
        _activity = activity;
        _timeout = effectiveTimeout;
        _idleTimeout = effectiveIdleTimeout;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lastActivityUtc = _timeProvider.GetUtcNow();
    }

    /// <summary>Configured per-request interpretation timeout.</summary>
    public TimeSpan Timeout => _timeout;

    /// <summary>Configured idle conversation-context expiry.</summary>
    public TimeSpan SessionIdleTimeout => _idleTimeout;

    /// <summary>
    /// Interprets one utterance in the active conversation session. Empty input is
    /// passed to the language adapter and interpreted as unknown. Requests are
    /// serialized so concurrent callers cannot interleave conversation state.
    /// </summary>
    /// <param name="input">Untrusted user text; never executed and never written to activity logs.</param>
    /// <param name="cancellationToken">Cancels waiting or the interpretation request.</param>
    /// <returns>
    /// A typed result. Timeouts, cancellation and unexpected adapter failures
    /// return a non-success result with <see cref="LanguageInteractionResult.SessionReset"/>
    /// set when the conversation session was recycled. If context expired after
    /// inactivity, a fresh session is used and <see cref="LanguageInteractionResult.SessionExpired"/>
    /// is set.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public Task<LanguageInteractionResult> InterpretAsync(
        string input,
        CancellationToken cancellationToken = default) =>
        InterpretCoreAsync(input, isCorrection: false, cancellationToken);

    /// <summary>
    /// Interprets an explicit user correction. Any pending clarification and
    /// collected context in the active session are discarded before the corrected
    /// text is interpreted fresh, and a new session is started if the previous
    /// context had expired. This changes conversation context only; it does not
    /// record durable vocabulary learning or execute anything.
    /// </summary>
    /// <param name="correctedInput">Corrected user text; treated as untrusted data.</param>
    /// <param name="cancellationToken">Cancels waiting or the interpretation request.</param>
    /// <returns>A typed interpretation result with <see cref="LanguageInteractionResult.IsCorrection"/> set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="correctedInput"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public Task<LanguageInteractionResult> InterpretCorrectionAsync(
        string correctedInput,
        CancellationToken cancellationToken = default) =>
        InterpretCoreAsync(correctedInput, isCorrection: true, cancellationToken);

    /// <summary>
    /// Explicitly abandons the active pending clarification or disambiguation while
    /// keeping the conversation session usable for a fresh request.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting before any session state changes.</param>
    /// <returns>A typed session control result; never executes an operation.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public async Task<LanguageSessionActionResult> AbandonPendingAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var started = _timeProvider.GetTimestamp();

        if (cancellationToken.IsCancellationRequested)
        {
            await RecordActivitySafeAsync(
                "language.session.abandon",
                ActivityStatus.Cancelled,
                ActivitySeverity.Information,
                "abandon request cancelled",
                new Dictionary<string, string> { ["reason"] = "cancelled" },
                null,
                ElapsedMilliseconds(started)).ConfigureAwait(false);
            return new LanguageSessionActionResult(
                false,
                LanguageSessionActionStatus.Cancelled,
                "The request to abandon the clarification was cancelled.");
        }

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new LanguageSessionActionResult(
                false,
                LanguageSessionActionStatus.Cancelled,
                "The request to abandon the clarification was cancelled.");
        }

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var sessionExpired = await ExpireIdleSessionIfNeededAsync().ConfigureAwait(false);
            var session = _session;
            if (session is null || !session.HasPendingQuestion)
            {
                return new LanguageSessionActionResult(
                    true,
                    LanguageSessionActionStatus.NothingPending,
                    sessionExpired
                        ? "The previous conversation context expired after inactivity. There is no pending clarification to abandon."
                        : "There is no pending clarification to abandon.",
                    SessionReset: false,
                    SessionExpired: sessionExpired);
            }

            try
            {
                session.Cancel();
                _lastActivityUtc = _timeProvider.GetUtcNow();
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    "language.session.abandon",
                    ActivityStatus.Succeeded,
                    ActivitySeverity.Information,
                    "pending clarification abandoned",
                    null,
                    null,
                    duration).ConfigureAwait(false);
                return new LanguageSessionActionResult(
                    true,
                    LanguageSessionActionStatus.Abandoned,
                    "The pending clarification was abandoned. The conversation session remains active.",
                    SessionReset: false,
                    SessionExpired: sessionExpired);
            }
            catch (Exception ex)
            {
                _session = null;
                CloseSessionSafe(session);
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    "language.session.abandon",
                    ActivityStatus.Failed,
                    ActivitySeverity.Error,
                    "abandon failed",
                    new Dictionary<string, string>
                    {
                        ["reason"] = "adapterError",
                        ["errorType"] = ex.GetType().Name
                    },
                    null,
                    duration).ConfigureAwait(false);
                return new LanguageSessionActionResult(
                    false,
                    LanguageSessionActionStatus.Failed,
                    "The pending clarification could not be abandoned. The conversation session was reset.",
                    SessionReset: true,
                    SessionExpired: sessionExpired);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Closes and discards the active conversation session.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the session has been discarded.</returns>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public async Task ResetSessionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var session = _session;
            _session = null;
            if (session is not null)
            {
                CloseSessionSafe(session);
            }

            await RecordActivitySafeAsync(
                "language.session.reset",
                ActivityStatus.Succeeded,
                ActivitySeverity.Information,
                "conversation session reset",
                null,
                null,
                null).ConfigureAwait(false);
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
        var session = _session;
        _session = null;
        if (session is not null)
        {
            CloseSessionSafe(session);
        }

        _gate.Dispose();
    }

    private async Task<LanguageInteractionResult> InterpretCoreAsync(
        string input,
        bool isCorrection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var action = isCorrection ? "language.correct" : "language.interpret";
        var started = _timeProvider.GetTimestamp();
        if (cancellationToken.IsCancellationRequested)
        {
            await RecordActivitySafeAsync(
                action,
                ActivityStatus.Cancelled,
                ActivitySeverity.Information,
                "interpretation cancelled",
                new Dictionary<string, string> { ["reason"] = "cancelled" },
                null,
                null).ConfigureAwait(false);
            return new LanguageInteractionResult(
                false,
                LanguageInteractionStatus.Cancelled,
                null,
                "The interpretation request was cancelled.",
                ElapsedMilliseconds(started),
                SessionReset: false,
                SessionExpired: false,
                IsCorrection: isCorrection);
        }

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new LanguageInteractionResult(
                false,
                LanguageInteractionStatus.Cancelled,
                null,
                "The interpretation request was cancelled.",
                ElapsedMilliseconds(started),
                SessionReset: false,
                SessionExpired: false,
                IsCorrection: isCorrection);
        }

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (input.Length > MaxInputLength)
            {
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    action,
                    ActivityStatus.Denied,
                    ActivitySeverity.Warning,
                    "input rejected",
                    new Dictionary<string, string>
                    {
                        ["reason"] = "inputTooLong",
                        ["inputLength"] = input.Length.ToString(CultureInfo.InvariantCulture)
                    },
                    null,
                    duration).ConfigureAwait(false);
                return new LanguageInteractionResult(
                    false,
                    LanguageInteractionStatus.InvalidInput,
                    null,
                    $"Input exceeds the maximum supported length of {MaxInputLength} characters.",
                    duration,
                    SessionReset: false,
                    SessionExpired: false,
                    IsCorrection: isCorrection);
            }

            var sessionExpired = await ExpireIdleSessionIfNeededAsync().ConfigureAwait(false);
            var session = _session ??= CreateTrackedSession();
            CancellationTokenSource? linked = null;
            Task<InterpretationEnvelope>? task = null;
            var abandoned = false;

            try
            {
                var hadPendingQuestion = false;
                if (isCorrection)
                {
                    hadPendingQuestion = session.HasPendingQuestion;
                    session.Cancel();
                }

                linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                linked.CancelAfter(_timeout);
                var token = linked.Token;
                task = Task.Run(() => _language.Interpret(session, input, token), CancellationToken.None);

                var envelope = await task.WaitAsync(_timeout, cancellationToken).ConfigureAwait(false);
                _lastActivityUtc = _timeProvider.GetUtcNow();
                var duration = ElapsedMilliseconds(started);
                await RecordInterpretationActivitySafeAsync(
                    action,
                    envelope,
                    duration,
                    isCorrection,
                    hadPendingQuestion).ConfigureAwait(false);
                return new LanguageInteractionResult(
                    true,
                    LanguageInteractionStatus.Succeeded,
                    envelope,
                    null,
                    duration,
                    SessionReset: false,
                    SessionExpired: sessionExpired,
                    IsCorrection: isCorrection);
            }
            catch (TimeoutException)
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                return await TimedOutResultAsync(started, action, isCorrection, sessionExpired).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    action,
                    ActivityStatus.Cancelled,
                    ActivitySeverity.Information,
                    "interpretation cancelled",
                    new Dictionary<string, string> { ["reason"] = "cancelled" },
                    null,
                    duration).ConfigureAwait(false);
                return new LanguageInteractionResult(
                    false,
                    LanguageInteractionStatus.Cancelled,
                    null,
                    "The interpretation request was cancelled. The conversation session was reset.",
                    duration,
                    SessionReset: true,
                    SessionExpired: sessionExpired,
                    IsCorrection: isCorrection);
            }
            catch (OperationCanceledException) when (linked is { IsCancellationRequested: true })
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                return await TimedOutResultAsync(started, action, isCorrection, sessionExpired).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    action,
                    ActivityStatus.Failed,
                    ActivitySeverity.Error,
                    "interpretation failed",
                    new Dictionary<string, string>
                    {
                        ["reason"] = "adapterError",
                        ["errorType"] = ex.GetType().Name
                    },
                    null,
                    duration).ConfigureAwait(false);
                return new LanguageInteractionResult(
                    false,
                    LanguageInteractionStatus.Failed,
                    null,
                    "The language engine could not interpret the request. The conversation session was reset.",
                    duration,
                    SessionReset: true,
                    SessionExpired: sessionExpired,
                    IsCorrection: isCorrection);
            }
            finally
            {
                if (!abandoned)
                {
                    linked?.Dispose();
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> ExpireIdleSessionIfNeededAsync()
    {
        var session = _session;
        if (session is null)
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow();
        if (now - _lastActivityUtc < _idleTimeout)
        {
            return false;
        }

        _session = null;
        CloseSessionSafe(session);
        await RecordActivitySafeAsync(
            "language.session.expired",
            ActivityStatus.Succeeded,
            ActivitySeverity.Information,
            "conversation context expired",
            new Dictionary<string, string>
            {
                ["reason"] = "idleTimeout",
                ["idleTimeoutMs"] = ((long)_idleTimeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)
            },
            null,
            null).ConfigureAwait(false);
        return true;
    }

    private ILanguageSession CreateTrackedSession()
    {
        var session = _language.CreateSession();
        _session = session;
        _lastActivityUtc = _timeProvider.GetUtcNow();
        return session;
    }

    private async Task<LanguageInteractionResult> TimedOutResultAsync(
        long started,
        string action,
        bool isCorrection,
        bool sessionExpired)
    {
        var duration = ElapsedMilliseconds(started);
        await RecordActivitySafeAsync(
            action,
            ActivityStatus.Failed,
            ActivitySeverity.Warning,
            "interpretation timed out",
            new Dictionary<string, string>
            {
                ["reason"] = "timeout",
                ["timeoutMs"] = ((long)_timeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)
            },
            null,
            duration).ConfigureAwait(false);
        return new LanguageInteractionResult(
            false,
            LanguageInteractionStatus.TimedOut,
            null,
            $"The interpretation did not finish within {_timeout.TotalMilliseconds:0} ms. The conversation session was reset.",
            duration,
            SessionReset: true,
            SessionExpired: sessionExpired,
            IsCorrection: isCorrection);
    }

    private void AbandonSession(
        ILanguageSession session,
        Task<InterpretationEnvelope>? task,
        CancellationTokenSource? linked)
    {
        if (ReferenceEquals(_session, session))
        {
            _session = null;
        }

        if (linked is not null)
        {
            try
            {
                linked.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by a completed call path.
            }
        }

        if (task is null || task.IsCompleted)
        {
            CloseSessionSafe(session);
            linked?.Dispose();
            return;
        }

        _ = task.ContinueWith(
            completed =>
            {
                _ = completed.Exception;
                CloseSessionSafe(session);
                linked?.Dispose();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void CloseSessionSafe(ILanguageSession session)
    {
        try
        {
            _language.CloseSession(session);
        }
        catch (Exception)
        {
            // Session cleanup is best effort; the session is already unreachable.
        }
    }

    private Task RecordInterpretationActivitySafeAsync(
        string action,
        InterpretationEnvelope envelope,
        long durationMs,
        bool isCorrection,
        bool hadPendingQuestion)
    {
        var metadata = new Dictionary<string, string>
        {
            ["outcome"] = envelope.Outcome.ToString(),
            ["confidence"] = envelope.Confidence.Level.ToString(),
            ["move"] = envelope.Move.ToString(),
            ["followUp"] = envelope.IsFollowUp ? "true" : "false",
            ["hasProposal"] = envelope.ProposedPlan is null ? "false" : "true"
        };
        if (!string.IsNullOrWhiteSpace(envelope.IntentId))
        {
            metadata["intentId"] = envelope.IntentId;
        }

        if (isCorrection)
        {
            metadata["hadPendingQuestion"] = hadPendingQuestion ? "true" : "false";
        }

        var target = string.IsNullOrWhiteSpace(envelope.IntentId)
            ? $"outcome {envelope.Outcome}"
            : $"intent {envelope.IntentId}";

        return RecordActivitySafeAsync(
            action,
            ActivityStatus.Succeeded,
            ActivitySeverity.Information,
            target,
            metadata,
            envelope.CorrelationId,
            durationMs);
    }

    private async Task RecordActivitySafeAsync(
        string action,
        ActivityStatus status,
        ActivitySeverity severity,
        string? targetSummary,
        IReadOnlyDictionary<string, string>? metadata,
        string? correlationId,
        long? durationMs)
    {
        try
        {
            await _activity.RecordAsync(new ActivityEventDraft(
                "language",
                action,
                status,
                severity,
                Actor: "user",
                TargetSummary: targetSummary,
                DurationMs: durationMs,
                Metadata: metadata,
                CorrelationId: correlationId)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Activity recording must never break interpretation or session reset.
        }
    }

    private long ElapsedMilliseconds(long started) =>
        (long)Math.Round(
            _timeProvider.GetElapsedTime(started).TotalMilliseconds,
            MidpointRounding.AwayFromZero);
}
