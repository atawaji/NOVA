using System.Globalization;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Language;
using NOVA.Core.Activity;

namespace NOVA.Core.Language;

/// <summary>
/// Application-level coordination around <see cref="ILanguageService"/>. It owns
/// the active conversation session for the shell, applies a bounded timeout and
/// cancellation policy, recycles a session after timeout/failure so the next
/// request starts clean, and records privacy-minimized activity events. It never
/// executes OS actions and never logs raw utterance text.
/// </summary>
public sealed class LanguageInterpretationService : IDisposable
{
    /// <summary>Default maximum time allowed for one interpretation.</summary>
    public const int DefaultTimeoutMilliseconds = 5000;

    /// <summary>Maximum accepted input length in characters.</summary>
    public const int MaxInputLength = 8000;

    private readonly ILanguageService _language;
    private readonly IActivityService _activity;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ILanguageSession? _session;
    private bool _disposed;

    /// <summary>Creates a language interpretation service.</summary>
    /// <param name="language">Deterministic language adapter that returns declarative envelopes only.</param>
    /// <param name="activity">Activity service used for privacy-safe audit events.</param>
    /// <param name="timeout">Optional interpretation timeout; defaults to <see cref="DefaultTimeoutMilliseconds"/>.</param>
    /// <param name="timeProvider">Optional clock used for durations.</param>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> or <paramref name="activity"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is zero or negative.</exception>
    public LanguageInterpretationService(
        ILanguageService language,
        IActivityService activity,
        TimeSpan? timeout = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(activity);

        var effectiveTimeout = timeout ?? TimeSpan.FromMilliseconds(DefaultTimeoutMilliseconds);
        if (effectiveTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");
        }

        _language = language;
        _activity = activity;
        _timeout = effectiveTimeout;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Configured per-request interpretation timeout.</summary>
    public TimeSpan Timeout => _timeout;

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
    /// set when the conversation session was recycled.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The service has been disposed.</exception>
    public async Task<LanguageInteractionResult> InterpretAsync(
        string input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var started = _timeProvider.GetTimestamp();
        if (cancellationToken.IsCancellationRequested)
        {
            await RecordActivitySafeAsync(
                "language.interpret",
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
                false);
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
                false);
        }

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (input.Length > MaxInputLength)
            {
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    "language.interpret",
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
                    false);
            }

            var session = _session ??= _language.CreateSession();
            CancellationTokenSource? linked = null;
            Task<InterpretationEnvelope>? task = null;
            var abandoned = false;

            try
            {
                linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                linked.CancelAfter(_timeout);
                var token = linked.Token;
                task = Task.Run(() => _language.Interpret(session, input, token), CancellationToken.None);

                var envelope = await task.WaitAsync(_timeout, cancellationToken).ConfigureAwait(false);
                var duration = ElapsedMilliseconds(started);
                await RecordInterpretationActivitySafeAsync(envelope, duration).ConfigureAwait(false);
                return new LanguageInteractionResult(
                    true,
                    LanguageInteractionStatus.Succeeded,
                    envelope,
                    null,
                    duration,
                    false);
            }
            catch (TimeoutException)
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                return await TimedOutResultAsync(started).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    "language.interpret",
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
                    true);
            }
            catch (OperationCanceledException) when (linked is { IsCancellationRequested: true })
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                return await TimedOutResultAsync(started).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                abandoned = true;
                AbandonSession(session, task, linked);
                var duration = ElapsedMilliseconds(started);
                await RecordActivitySafeAsync(
                    "language.interpret",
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
                    true);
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

    private async Task<LanguageInteractionResult> TimedOutResultAsync(long started)
    {
        var duration = ElapsedMilliseconds(started);
        await RecordActivitySafeAsync(
            "language.interpret",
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
            true);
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

    private Task RecordInterpretationActivitySafeAsync(InterpretationEnvelope envelope, long durationMs)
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

        var target = string.IsNullOrWhiteSpace(envelope.IntentId)
            ? $"outcome {envelope.Outcome}"
            : $"intent {envelope.IntentId}";

        return RecordActivitySafeAsync(
            "language.interpret",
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
