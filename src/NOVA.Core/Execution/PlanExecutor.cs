using System.Collections.ObjectModel;
using System.Diagnostics;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Core.Activity;

namespace NOVA.Core.Execution;

/// <summary>
/// Executes canonical validated plans in resolved dependency order. Every execution
/// re-runs preflight integrity validation against the live registry and requires a
/// successful authorization decision before any implementation is invoked. Steps
/// run one at a time with per-step timeout, cooperative cancellation, progress
/// reporting, output verification, partial-failure handling, idempotency-aware
/// retry safety and privacy-safe activity audit. No plan executes until preflight
/// and authorization have both completed.
/// </summary>
public sealed class PlanExecutor
{
    private static readonly IReadOnlyDictionary<string, PlanParameterValue> EmptyOutputs =
        new ReadOnlyDictionary<string, PlanParameterValue>(
            new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal));

    private readonly PlanPreflightValidator _validator;
    private readonly ICapabilityImplementationLookup _implementations;
    private readonly IPlanAuthorizer _authorizer;
    private readonly IPlanStepVerifier _verifier;
    private readonly IActivityService? _activity;

    /// <summary>Creates a plan executor with deny-by-default authorization when none is supplied.</summary>
    /// <param name="registry">Capability registry used for preflight revalidation.</param>
    /// <param name="implementations">Optional implementation lookup; defaults to an empty registry.</param>
    /// <param name="authorizer">Optional authorization gate; defaults to <see cref="DenyAllPlanAuthorizer"/>.</param>
    /// <param name="verifier">Optional output verifier; defaults to <see cref="DeclaredOutputStepVerifier"/>.</param>
    /// <param name="activity">Optional activity service for privacy-safe audit events.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is null.</exception>
    public PlanExecutor(
        ICapabilityRegistry registry,
        ICapabilityImplementationLookup? implementations = null,
        IPlanAuthorizer? authorizer = null,
        IPlanStepVerifier? verifier = null,
        IActivityService? activity = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _validator = new PlanPreflightValidator(registry);
        _implementations = implementations ?? new CapabilityImplementationRegistry();
        _authorizer = authorizer ?? new DenyAllPlanAuthorizer();
        _verifier = verifier ?? new DeclaredOutputStepVerifier();
        _activity = activity;
    }

    /// <summary>
    /// Revalidates the plan, requests authorization for the exact canonical plan and,
    /// only when authorized, executes steps in order with timeout, cancellation,
    /// progress and verification.
    /// </summary>
    /// <param name="request">Execution request containing the validated plan and principal.</param>
    /// <param name="progress">Optional progress receiver.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The typed execution result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public async Task<PlanExecutionResult> ExecuteAsync(
        PlanExecutionRequest request,
        IProgress<PlanExecutionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var started = Stopwatch.GetTimestamp();
        var correlationId = string.IsNullOrWhiteSpace(request.CorrelationId)
            ? Guid.NewGuid().ToString("N")
            : request.CorrelationId.Trim();
        var principal = request.PrincipalId ?? string.Empty;
        var originalPlanHash = request.Plan?.PlanHash ?? string.Empty;
        var originalStepCount = request.Plan?.Steps?.Count ?? 0;

        var preflight = _validator.ValidateExisting(request.Plan);
        if (!preflight.IsValid || preflight.Plan is null)
        {
            var issue = preflight.Issues.FirstOrDefault();
            var rejected = BuildResult(
                PlanExecutionStatus.Rejected,
                originalPlanHash,
                correlationId,
                issue?.Code ?? "plan_invalid",
                preflight.Message,
                Array.Empty<PlanStepExecutionResult>(),
                originalStepCount,
                started,
                authorization: null);
            await RecordPlanActivitySafeAsync(principal, rejected, ActivityStatus.Denied, ActivitySeverity.Warning)
                .ConfigureAwait(false);
            return rejected;
        }

        var plan = preflight.Plan;
        if (cancellationToken.IsCancellationRequested)
        {
            var cancelled = BuildResult(
                PlanExecutionStatus.Cancelled,
                plan.PlanHash,
                correlationId,
                "cancelled",
                "Execution was cancelled before authorization.",
                Array.Empty<PlanStepExecutionResult>(),
                plan.Steps.Count,
                started,
                authorization: null);
            await RecordPlanActivitySafeAsync(principal, cancelled, ActivityStatus.Cancelled, ActivitySeverity.Information)
                .ConfigureAwait(false);
            return cancelled;
        }

        PlanAuthorizationDecision decision;
        try
        {
            decision = await _authorizer.AuthorizeAsync(
                new PlanAuthorizationRequest(
                    plan,
                    principal,
                    correlationId,
                    request.ConfirmationToken,
                    request.Context),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var cancelled = BuildResult(
                PlanExecutionStatus.Cancelled,
                plan.PlanHash,
                correlationId,
                "cancelled",
                "Execution was cancelled during authorization.",
                Array.Empty<PlanStepExecutionResult>(),
                plan.Steps.Count,
                started,
                authorization: null);
            await RecordPlanActivitySafeAsync(principal, cancelled, ActivityStatus.Cancelled, ActivitySeverity.Information)
                .ConfigureAwait(false);
            return cancelled;
        }
        catch (Exception)
        {
            decision = PlanAuthorizationDecision.Deny(
                "authorization_failed",
                "Authorization could not be completed; execution is denied.");
        }

        decision ??= PlanAuthorizationDecision.Deny(
            "authorization_failed",
            "Authorization returned no decision; execution is denied.");
        await RecordAuthorizationActivitySafeAsync(principal, plan, decision, correlationId)
            .ConfigureAwait(false);

        if (!decision.IsAllowed)
        {
            var safeDecision = new PlanAuthorizationDecision
            {
                IsAllowed = false,
                ReasonCode = SanitizeCode(decision.ReasonCode, "authorization_denied"),
                Message = SanitizeMessage(decision.Message, "The plan is not authorized to execute."),
                MissingPermissions = decision.MissingPermissions ?? Array.Empty<string>()
            };
            var denied = BuildResult(
                PlanExecutionStatus.Denied,
                plan.PlanHash,
                correlationId,
                safeDecision.ReasonCode,
                safeDecision.Message,
                Array.Empty<PlanStepExecutionResult>(),
                plan.Steps.Count,
                started,
                safeDecision);
            await RecordPlanActivitySafeAsync(principal, denied, ActivityStatus.Denied, ActivitySeverity.Warning)
                .ConfigureAwait(false);
            return denied;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            var cancelled = BuildResult(
                PlanExecutionStatus.Cancelled,
                plan.PlanHash,
                correlationId,
                "cancelled",
                "Execution was cancelled after authorization and before any step ran.",
                Array.Empty<PlanStepExecutionResult>(),
                plan.Steps.Count,
                started,
                decision);
            await RecordPlanActivitySafeAsync(principal, cancelled, ActivityStatus.Cancelled, ActivitySeverity.Information)
                .ConfigureAwait(false);
            return cancelled;
        }

        // Recheck the exact plan against the live registry after authorization so a
        // definition changed during authorization cannot execute under the old grant.
        var postAuthorization = _validator.ValidateExisting(plan);
        if (!postAuthorization.IsValid || postAuthorization.Plan is null)
        {
            var issue = postAuthorization.Issues.FirstOrDefault();
            var rejected = BuildResult(
                PlanExecutionStatus.Rejected,
                plan.PlanHash,
                correlationId,
                issue?.Code ?? "plan_invalid",
                postAuthorization.Message,
                Array.Empty<PlanStepExecutionResult>(),
                plan.Steps.Count,
                started,
                decision);
            await RecordPlanActivitySafeAsync(principal, rejected, ActivityStatus.Denied, ActivitySeverity.Warning)
                .ConfigureAwait(false);
            return rejected;
        }

        plan = postAuthorization.Plan;
        var implementations = new ICapabilityImplementation[plan.Steps.Count];
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            var implementation = _implementations.Find(step.Descriptor.Id, step.Descriptor.Version);
            if (implementation is null
                || !string.Equals(implementation.CapabilityId, step.Descriptor.Id, StringComparison.Ordinal)
                || !string.Equals(implementation.CapabilityVersion, step.Descriptor.Version, StringComparison.Ordinal))
            {
                var failed = BuildResult(
                    PlanExecutionStatus.Failed,
                    plan.PlanHash,
                    correlationId,
                    "implementation_unavailable",
                    "A validated capability has no bound implementation; no step was executed.",
                    Array.Empty<PlanStepExecutionResult>(),
                    plan.Steps.Count,
                    started,
                    decision);
                await RecordPlanActivitySafeAsync(principal, failed, ActivityStatus.Failed, ActivitySeverity.Error)
                    .ConfigureAwait(false);
                return failed;
            }

            implementations[index] = implementation;
        }

        ReportProgress(
            progress,
            new PlanExecutionProgress(
                plan.PlanHash,
                PlanProgressStage.Started,
                null,
                null,
                "Plan execution started."));
        await RecordPlanStartedActivitySafeAsync(principal, plan, correlationId).ConfigureAwait(false);

        var stepResults = new List<PlanStepExecutionResult>();
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];

            if (cancellationToken.IsCancellationRequested)
            {
                return await FinishAsync(
                    PlanExecutionStatus.Cancelled,
                    plan,
                    correlationId,
                    "cancelled",
                    "Execution was cancelled before the next step could run.",
                    stepResults,
                    started,
                    decision,
                    principal,
                    progress,
                    ActivityStatus.Cancelled,
                    ActivitySeverity.Information).ConfigureAwait(false);
            }

            var currentValidation = _validator.ValidateExisting(plan);
            if (!currentValidation.IsValid || currentValidation.Plan is null)
            {
                var issue = currentValidation.Issues.FirstOrDefault();
                var status = stepResults.Count == 0
                    ? PlanExecutionStatus.Rejected
                    : PlanExecutionStatus.Partial;
                var message = stepResults.Count == 0
                    ? "Execution was rejected because the plan is no longer valid against the live registry."
                    : "Execution stopped because a capability definition changed after preflight validation.";
                return await FinishAsync(
                    status,
                    plan,
                    correlationId,
                    issue?.Code ?? "plan_invalid",
                    message,
                    stepResults,
                    started,
                    decision,
                    principal,
                    progress,
                    status == PlanExecutionStatus.Rejected ? ActivityStatus.Denied : ActivityStatus.Failed,
                    status == PlanExecutionStatus.Rejected ? ActivitySeverity.Warning : ActivitySeverity.Error)
                    .ConfigureAwait(false);
            }

            plan = currentValidation.Plan;
            var implementation = _implementations.Find(step.Descriptor.Id, step.Descriptor.Version);
            if (implementation is null
                || !string.Equals(implementation.CapabilityId, step.Descriptor.Id, StringComparison.Ordinal)
                || !string.Equals(implementation.CapabilityVersion, step.Descriptor.Version, StringComparison.Ordinal))
            {
                var status = stepResults.Count == 0
                    ? PlanExecutionStatus.Failed
                    : PlanExecutionStatus.Partial;
                return await FinishAsync(
                    status,
                    plan,
                    correlationId,
                    "implementation_unavailable",
                    "A validated capability has no bound implementation.",
                    stepResults,
                    started,
                    decision,
                    principal,
                    progress,
                    ActivityStatus.Failed,
                    ActivitySeverity.Error).ConfigureAwait(false);
            }

            ReportProgress(
                progress,
                new PlanExecutionProgress(
                    plan.PlanHash,
                    PlanProgressStage.StepStarted,
                    step.ExecutionOrder,
                    step.Descriptor.Id,
                    $"Step {step.ExecutionOrder} started."));
            await RecordStepStartedActivitySafeAsync(principal, plan, step, correlationId)
                .ConfigureAwait(false);

            var stepStarted = Stopwatch.GetTimestamp();
            var timeoutSeconds = step.Descriptor.TimeoutSeconds is > 0 and <= PlanContract.MaxTimeoutSeconds
                ? step.Descriptor.TimeoutSeconds
                : PlanContract.DefaultTimeoutSeconds;
            var awaitResult = await AwaitStepAsync(
                implementation,
                new CapabilityStepRequest(
                    step.StepId,
                    step.Descriptor.Id,
                    step.Descriptor.Version,
                    plan.PlanHash,
                    correlationId,
                    principal,
                    step.Parameters),
                TimeSpan.FromSeconds(timeoutSeconds),
                cancellationToken).ConfigureAwait(false);
            var duration = Stopwatch.GetElapsedTime(stepStarted);

            var stepResult = BuildStepResult(step, awaitResult, duration);
            stepResults.Add(stepResult);
            await RecordStepFinishedActivitySafeAsync(principal, plan, stepResult, correlationId)
                .ConfigureAwait(false);

            var stepStage = stepResult.Status switch
            {
                PlanStepExecutionStatus.Succeeded => PlanProgressStage.StepSucceeded,
                PlanStepExecutionStatus.Failed => PlanProgressStage.StepFailed,
                PlanStepExecutionStatus.VerificationFailed => PlanProgressStage.StepVerificationFailed,
                PlanStepExecutionStatus.TimedOut => PlanProgressStage.StepTimedOut,
                PlanStepExecutionStatus.Cancelled => PlanProgressStage.StepCancelled,
                _ => PlanProgressStage.StepOutcomeUnknown
            };
            var stepMessage = stepResult.Status switch
            {
                PlanStepExecutionStatus.Succeeded => $"Step {step.ExecutionOrder} completed and was verified.",
                PlanStepExecutionStatus.Failed => $"Step {step.ExecutionOrder} failed.",
                PlanStepExecutionStatus.VerificationFailed => $"Step {step.ExecutionOrder} failed verification.",
                PlanStepExecutionStatus.TimedOut => $"Step {step.ExecutionOrder} timed out.",
                PlanStepExecutionStatus.Cancelled => $"Step {step.ExecutionOrder} was cancelled.",
                _ => $"Step {step.ExecutionOrder} has an unknown outcome."
            };
            ReportProgress(
                progress,
                new PlanExecutionProgress(
                    plan.PlanHash,
                    stepStage,
                    step.ExecutionOrder,
                    step.Descriptor.Id,
                    stepMessage));

            if (stepResult.Status != PlanStepExecutionStatus.Succeeded)
            {
                PlanExecutionStatus status;
                ActivityStatus activityStatus;
                ActivitySeverity severity;
                switch (stepResult.Status)
                {
                    case PlanStepExecutionStatus.VerificationFailed:
                    case PlanStepExecutionStatus.Failed:
                        status = stepResults.Any(result => result.Status == PlanStepExecutionStatus.Succeeded)
                            ? PlanExecutionStatus.Partial
                            : PlanExecutionStatus.Failed;
                        activityStatus = ActivityStatus.Failed;
                        severity = ActivitySeverity.Error;
                        break;
                    case PlanStepExecutionStatus.TimedOut:
                        status = PlanExecutionStatus.TimedOut;
                        activityStatus = ActivityStatus.Failed;
                        severity = ActivitySeverity.Warning;
                        break;
                    case PlanStepExecutionStatus.Cancelled:
                        status = PlanExecutionStatus.Cancelled;
                        activityStatus = ActivityStatus.Cancelled;
                        severity = ActivitySeverity.Information;
                        break;
                    default:
                        status = PlanExecutionStatus.OutcomeUnknown;
                        activityStatus = ActivityStatus.Failed;
                        severity = ActivitySeverity.Error;
                        break;
                }

                return await FinishAsync(
                    status,
                    plan,
                    correlationId,
                    stepResult.ErrorCode ?? "execution_stopped",
                    stepResult.Message,
                    stepResults,
                    started,
                    decision,
                    principal,
                    progress,
                    activityStatus,
                    severity).ConfigureAwait(false);
            }
        }

        return await FinishAsync(
            PlanExecutionStatus.Succeeded,
            plan,
            correlationId,
            null,
            "All steps completed and were verified.",
            stepResults,
            started,
            decision,
            principal,
            progress,
            ActivityStatus.Succeeded,
            ActivitySeverity.Information).ConfigureAwait(false);
    }

    private async Task<PlanExecutionResult> FinishAsync(
        PlanExecutionStatus status,
        ValidatedPlan plan,
        string correlationId,
        string? errorCode,
        string message,
        List<PlanStepExecutionResult> steps,
        long started,
        PlanAuthorizationDecision? authorization,
        string principal,
        IProgress<PlanExecutionProgress>? progress,
        ActivityStatus activityStatus,
        ActivitySeverity severity)
    {
        var result = BuildResult(
            status,
            plan.PlanHash,
            correlationId,
            errorCode,
            message,
            steps,
            plan.Steps.Count,
            started,
            authorization);
        ReportProgress(
            progress,
            new PlanExecutionProgress(
                plan.PlanHash,
                PlanProgressStage.Completed,
                null,
                null,
                $"Plan execution finished: {status}."));
        await RecordPlanActivitySafeAsync(principal, result, activityStatus, severity).ConfigureAwait(false);
        return result;
    }

    private static PlanExecutionResult BuildResult(
        PlanExecutionStatus status,
        string planHash,
        string correlationId,
        string? errorCode,
        string message,
        IReadOnlyList<PlanStepExecutionResult> steps,
        int plannedStepCount,
        long started,
        PlanAuthorizationDecision? authorization)
    {
        var safeStatus = status;
        var safeCode = errorCode is null ? null : SanitizeCode(errorCode, "execution_stopped");
        var safeMessage = SanitizeMessage(message, "Plan execution finished.");
        var duration = Stopwatch.GetElapsedTime(started);
        var readOnlySteps = new ReadOnlyCollection<PlanStepExecutionResult>(steps.ToArray());
        return new PlanExecutionResult(
            safeStatus,
            planHash,
            correlationId,
            safeCode,
            safeMessage,
            readOnlySteps,
            plannedStepCount,
            duration,
            ComputeRetrySafe(safeStatus, readOnlySteps),
            authorization);
    }

    private static bool ComputeRetrySafe(
        PlanExecutionStatus status,
        IReadOnlyList<PlanStepExecutionResult> steps)
    {
        if (status == PlanExecutionStatus.Succeeded)
        {
            return steps.All(step => step.IsIdempotent);
        }

        // A non-idempotent step that succeeded, was cancelled, timed out, failed
        // verification or has an unknown outcome can duplicate side effects if the
        // whole plan is retried. A known Failed result is safe because the
        // implementation contract guarantees no uncertain side effect.
        return !steps.Any(step =>
            !step.IsIdempotent
            && step.Status != PlanStepExecutionStatus.Failed);
    }

    private PlanStepExecutionResult BuildStepResult(
        ValidatedPlanStep step,
        StepAwaitResult awaitResult,
        TimeSpan duration)
    {
        switch (awaitResult.Kind)
        {
            case StepAwaitKind.Returned:
            {
                var returned = awaitResult.Result;
                if (returned is null)
                {
                    var outcomeUnknown = !step.Descriptor.IsIdempotent;
                    return CreateStepResult(
                        step,
                        outcomeUnknown
                            ? PlanStepExecutionStatus.OutcomeUnknown
                            : PlanStepExecutionStatus.Failed,
                        EmptyOutputs,
                        outcomeUnknown ? "step_result_missing" : "step_failed",
                        "The capability returned no result.",
                        duration,
                        NotRun(step));
                }

                switch (returned.Disposition)
                {
                    case CapabilityStepDisposition.Succeeded:
                    {
                        var outputs = CopyOutputs(returned.Outputs);
                        StepVerificationResult verification;
                        try
                        {
                            verification = _verifier.Verify(step, outputs);
                        }
                        catch (Exception)
                        {
                            verification = StepVerificationResult.Failure(
                                "verification_failed",
                                "Verification could not be completed.");
                        }

                        if (verification is not null && verification.Verified)
                        {
                            var summary = SanitizeMessage(
                                verification.Summary,
                                "Outputs matched the declared capability contract.");
                            var message = SanitizeMessage(
                                returned.Message,
                                "Step completed and outputs were verified.");
                            return CreateStepResult(
                                step,
                                PlanStepExecutionStatus.Succeeded,
                                outputs,
                                null,
                                message,
                                duration,
                                new PlanStepVerification(
                                    PlanStepVerificationStatus.Verified,
                                    summary,
                                    null,
                                    outputs.Count));
                        }

                        var code = SanitizeCode(verification?.ErrorCode, "verification_failed");
                        var failedSummary = SanitizeMessage(
                            verification?.Summary,
                            "The step result failed verification.");
                        return CreateStepResult(
                            step,
                            PlanStepExecutionStatus.VerificationFailed,
                            EmptyOutputs,
                            code,
                            "The step result failed verification.",
                            duration,
                            new PlanStepVerification(
                                PlanStepVerificationStatus.Failed,
                                failedSummary,
                                code,
                                outputs.Count));
                    }
                    case CapabilityStepDisposition.Failed:
                        return CreateStepResult(
                            step,
                            PlanStepExecutionStatus.Failed,
                            EmptyOutputs,
                            SanitizeCode(returned.ErrorCode, "step_failed"),
                            SanitizeMessage(returned.Message, "The step failed."),
                            duration,
                            NotRun(step));
                    case CapabilityStepDisposition.OutcomeUnknown:
                        return CreateStepResult(
                            step,
                            PlanStepExecutionStatus.OutcomeUnknown,
                            EmptyOutputs,
                            SanitizeCode(returned.ErrorCode, "step_outcome_unknown"),
                            SanitizeMessage(returned.Message, "The step outcome is unknown."),
                            duration,
                            NotRun(step));
                    default:
                    {
                        var unknown = !step.Descriptor.IsIdempotent;
                        return CreateStepResult(
                            step,
                            unknown
                                ? PlanStepExecutionStatus.OutcomeUnknown
                                : PlanStepExecutionStatus.Failed,
                            EmptyOutputs,
                            unknown ? "step_result_invalid" : "step_failed",
                            "The capability returned an unsupported result.",
                            duration,
                            NotRun(step));
                    }
                }
            }
            case StepAwaitKind.TimedOut:
            {
                if (!step.Descriptor.IsIdempotent)
                {
                    return CreateStepResult(
                        step,
                        PlanStepExecutionStatus.OutcomeUnknown,
                        EmptyOutputs,
                        "step_timeout_outcome_unknown",
                        "The step timed out after it started and side effects may have occurred.",
                        duration,
                        NotRun(step));
                }

                return CreateStepResult(
                    step,
                    PlanStepExecutionStatus.TimedOut,
                    EmptyOutputs,
                    "step_timeout",
                    "The step timed out before completion.",
                    duration,
                    NotRun(step));
            }
            case StepAwaitKind.Cancelled:
            {
                if (!step.Descriptor.IsIdempotent)
                {
                    return CreateStepResult(
                        step,
                        PlanStepExecutionStatus.OutcomeUnknown,
                        EmptyOutputs,
                        "step_cancelled_outcome_unknown",
                        "The step was cancelled after it started and side effects may have occurred.",
                        duration,
                        NotRun(step));
                }

                return CreateStepResult(
                    step,
                    PlanStepExecutionStatus.Cancelled,
                    EmptyOutputs,
                    "cancelled",
                    "The step was cancelled before completion.",
                    duration,
                    NotRun(step));
            }
            default:
            {
                if (!step.Descriptor.IsIdempotent)
                {
                    return CreateStepResult(
                        step,
                        PlanStepExecutionStatus.OutcomeUnknown,
                        EmptyOutputs,
                        "step_exception_outcome_unknown",
                        "The step failed unexpectedly after it started and side effects may have occurred.",
                        duration,
                        NotRun(step));
                }

                return CreateStepResult(
                    step,
                    PlanStepExecutionStatus.Failed,
                    EmptyOutputs,
                    "step_failed",
                    "The step failed unexpectedly. Diagnostics were redacted.",
                    duration,
                    NotRun(step));
            }
        }
    }

    private static PlanStepExecutionResult CreateStepResult(
        ValidatedPlanStep step,
        PlanStepExecutionStatus status,
        IReadOnlyDictionary<string, PlanParameterValue> outputs,
        string? errorCode,
        string message,
        TimeSpan duration,
        PlanStepVerification verification) =>
        new(
            step.StepId,
            step.ExecutionOrder,
            step.Descriptor.Id,
            step.Descriptor.Version,
            step.Descriptor.Risk,
            step.Descriptor.IsIdempotent,
            status,
            outputs,
            errorCode,
            message,
            duration,
            verification);

    private static PlanStepVerification NotRun(ValidatedPlanStep step) =>
        new(
            PlanStepVerificationStatus.NotRun,
            $"Verification did not run. Strategy: {step.Descriptor.VerificationStrategy}");

    private static IReadOnlyDictionary<string, PlanParameterValue> CopyOutputs(
        IReadOnlyDictionary<string, PlanParameterValue>? outputs)
    {
        if (outputs is null || outputs.Count == 0)
        {
            return EmptyOutputs;
        }

        var copy = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        foreach (var pair in outputs)
        {
            if (pair.Key is not null)
            {
                copy[pair.Key] = pair.Value!;
            }
        }

        return new ReadOnlyDictionary<string, PlanParameterValue>(copy);
    }

    private static async Task<StepAwaitResult> AwaitStepAsync(
        ICapabilityImplementation implementation,
        CapabilityStepRequest request,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var timeoutCts = new CancellationTokenSource(timeout);
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        Task<CapabilityStepResult>? task = null;
        var disposeWithTask = false;
        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return StepAwaitResult.Cancelled();
            }

            try
            {
                task = implementation.ExecuteAsync(request, linkedCts.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return StepAwaitResult.Cancelled();
            }
            catch (Exception ex)
            {
                return StepAwaitResult.Threw(ex.GetType().Name);
            }

            if (task is null)
            {
                return StepAwaitResult.Returned(null);
            }

            var cancellationSignal = Task.Delay(Timeout.InfiniteTimeSpan, linkedCts.Token);
            var winner = await Task.WhenAny(task, cancellationSignal).ConfigureAwait(false);
            if (ReferenceEquals(winner, task))
            {
                var timedOut = timeoutCts.IsCancellationRequested;
                timeoutCts.Cancel();
                try
                {
                    var result = await task.ConfigureAwait(false);
                    return StepAwaitResult.Returned(result);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return StepAwaitResult.Cancelled();
                }
                catch (OperationCanceledException) when (timedOut)
                {
                    return StepAwaitResult.TimedOut();
                }
                catch (OperationCanceledException)
                {
                    return StepAwaitResult.Threw(nameof(OperationCanceledException));
                }
                catch (Exception ex)
                {
                    return StepAwaitResult.Threw(ex.GetType().Name);
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                linkedCts.Cancel();
                if (!task.IsCompleted)
                {
                    disposeWithTask = true;
                }

                return StepAwaitResult.Cancelled();
            }

            timeoutCts.Cancel();
            linkedCts.Cancel();
            if (!task.IsCompleted)
            {
                disposeWithTask = true;
            }

            return StepAwaitResult.TimedOut();
        }
        finally
        {
            if (!disposeWithTask || task is null)
            {
                timeoutCts.Dispose();
                linkedCts.Dispose();
            }
            else
            {
                _ = task.ContinueWith(
                    completed =>
                    {
                        _ = completed.Exception;
                        timeoutCts.Dispose();
                        linkedCts.Dispose();
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }

    private void ReportProgress(IProgress<PlanExecutionProgress>? progress, PlanExecutionProgress update)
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
            // Progress reporting must never break plan validation or execution.
        }
    }

    private async Task RecordPlanStartedActivitySafeAsync(
        string principal,
        ValidatedPlan plan,
        string correlationId)
    {
        if (_activity is null)
        {
            return;
        }

        await RecordActivitySafeAsync(new ActivityEventDraft(
            "planning",
            "plan.execution",
            ActivityStatus.Started,
            ActivitySeverity.Information,
            Actor: SafeActor(principal),
            TargetSummary: "plan execution",
            Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["planHash"] = plan.PlanHash,
                ["stepCount"] = plan.Steps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["risk"] = plan.HighestRisk.ToString(),
                ["requiresConfirmation"] = plan.RequiresConfirmation ? "true" : "false"
            },
            CorrelationId: correlationId)).ConfigureAwait(false);
    }

    private async Task RecordAuthorizationActivitySafeAsync(
        string principal,
        ValidatedPlan plan,
        PlanAuthorizationDecision decision,
        string correlationId)
    {
        if (_activity is null)
        {
            return;
        }

        await RecordActivitySafeAsync(new ActivityEventDraft(
            "planning",
            "plan.authorization",
            decision.IsAllowed ? ActivityStatus.Succeeded : ActivityStatus.Denied,
            decision.IsAllowed ? ActivitySeverity.Information : ActivitySeverity.Warning,
            Actor: SafeActor(principal),
            TargetSummary: "plan authorization",
            Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["planHash"] = plan.PlanHash,
                ["reasonCode"] = SanitizeCode(decision.ReasonCode, decision.IsAllowed ? "authorized" : "authorization_denied"),
                ["requiredPermissionCount"] = plan.RequiredPermissions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["missingPermissionCount"] = (decision.MissingPermissions?.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            CorrelationId: correlationId)).ConfigureAwait(false);
    }

    private async Task RecordPlanActivitySafeAsync(
        string principal,
        PlanExecutionResult result,
        ActivityStatus status,
        ActivitySeverity severity)
    {
        if (_activity is null)
        {
            return;
        }

        var succeeded = result.Steps.Count(step => step.Status == PlanStepExecutionStatus.Succeeded);
        var failed = result.Steps.Count(step => step.Status != PlanStepExecutionStatus.Succeeded);
        await RecordActivitySafeAsync(new ActivityEventDraft(
            "planning",
            "plan.execution",
            status,
            severity,
            Actor: SafeActor(principal),
            TargetSummary: "plan execution",
            DurationMs: (long)Math.Max(0, result.Duration.TotalMilliseconds),
            Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["planHash"] = result.PlanHash,
                ["status"] = result.Status.ToString(),
                ["errorCode"] = result.ErrorCode ?? "none",
                ["plannedStepCount"] = result.PlannedStepCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["attemptedStepCount"] = result.Steps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["succeededStepCount"] = succeeded.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["unsuccessfulStepCount"] = failed.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["retrySafe"] = result.IsRetrySafe ? "true" : "false"
            },
            CorrelationId: result.CorrelationId)).ConfigureAwait(false);
    }

    private async Task RecordStepStartedActivitySafeAsync(
        string principal,
        ValidatedPlan plan,
        ValidatedPlanStep step,
        string correlationId)
    {
        if (_activity is null)
        {
            return;
        }

        await RecordActivitySafeAsync(new ActivityEventDraft(
            "execution",
            "execution.step",
            ActivityStatus.Started,
            ActivitySeverity.Information,
            Actor: SafeActor(principal),
            CapabilityId: step.Descriptor.Id,
            TargetSummary: "capability step",
            Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["planHash"] = plan.PlanHash,
                ["stepOrder"] = step.ExecutionOrder.ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            CorrelationId: correlationId)).ConfigureAwait(false);
    }

    private async Task RecordStepFinishedActivitySafeAsync(
        string principal,
        ValidatedPlan plan,
        PlanStepExecutionResult stepResult,
        string correlationId)
    {
        if (_activity is null)
        {
            return;
        }

        var (status, severity) = stepResult.Status switch
        {
            PlanStepExecutionStatus.Succeeded => (ActivityStatus.Succeeded, ActivitySeverity.Information),
            PlanStepExecutionStatus.Cancelled => (ActivityStatus.Cancelled, ActivitySeverity.Information),
            PlanStepExecutionStatus.TimedOut => (ActivityStatus.Failed, ActivitySeverity.Warning),
            PlanStepExecutionStatus.VerificationFailed => (ActivityStatus.Failed, ActivitySeverity.Warning),
            PlanStepExecutionStatus.Failed => (ActivityStatus.Failed, ActivitySeverity.Error),
            _ => (ActivityStatus.Failed, ActivitySeverity.Error)
        };

        await RecordActivitySafeAsync(new ActivityEventDraft(
            "execution",
            "execution.step",
            status,
            severity,
            Actor: SafeActor(principal),
            CapabilityId: stepResult.CapabilityId,
            TargetSummary: "capability step",
            DurationMs: (long)Math.Max(0, stepResult.Duration.TotalMilliseconds),
            Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["planHash"] = plan.PlanHash,
                ["stepOrder"] = stepResult.ExecutionOrder.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["status"] = stepResult.Status.ToString(),
                ["errorCode"] = stepResult.ErrorCode ?? "none",
                ["verification"] = stepResult.Verification.Status.ToString()
            },
            CorrelationId: correlationId)).ConfigureAwait(false);
    }

    private async Task RecordActivitySafeAsync(ActivityEventDraft draft)
    {
        if (_activity is null)
        {
            return;
        }

        try
        {
            await _activity.RecordAsync(draft).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Audit failures must never break or alter plan execution outcomes.
        }
    }

    private static string SafeActor(string principal) =>
        string.IsNullOrWhiteSpace(principal) ? "anonymous" : principal.Trim();

    private static string SanitizeCode(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 64)
        {
            return fallback;
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character)
                && character is not '_' and not '.' and not '-')
            {
                return fallback;
            }
        }

        return trimmed;
    }

    private static string SanitizeMessage(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var chars = new List<char>(Math.Min(value.Length, 240));
        foreach (var character in value)
        {
            if (chars.Count >= 240)
            {
                break;
            }

            chars.Add(char.IsControl(character) ? ' ' : character);
        }

        var sanitized = new string(chars.ToArray()).Trim();
        return sanitized.Length == 0 ? fallback : sanitized;
    }

    private enum StepAwaitKind
    {
        Returned,
        TimedOut,
        Cancelled,
        Threw
    }

    private sealed record StepAwaitResult(
        StepAwaitKind Kind,
        CapabilityStepResult? Result,
        string? ExceptionType)
    {
        public static StepAwaitResult Returned(CapabilityStepResult? result) =>
            new(StepAwaitKind.Returned, result, null);

        public static StepAwaitResult TimedOut() =>
            new(StepAwaitKind.TimedOut, null, null);

        public static StepAwaitResult Cancelled() =>
            new(StepAwaitKind.Cancelled, null, null);

        public static StepAwaitResult Threw(string exceptionType) =>
            new(StepAwaitKind.Threw, null, exceptionType);
    }
}
