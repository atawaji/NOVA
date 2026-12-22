using NOVA.Contracts.Capabilities;

namespace NOVA.Contracts.Execution;

/// <summary>Typed overall outcome of one plan execution request.</summary>
public enum PlanExecutionStatus
{
    /// <summary>All steps completed and their outputs passed verification.</summary>
    Succeeded,

    /// <summary>Some steps completed and verified, then a later step failed.</summary>
    Partial,

    /// <summary>Execution failed before any step was verified.</summary>
    Failed,

    /// <summary>Execution stopped because cancellation was requested.</summary>
    Cancelled,

    /// <summary>Execution stopped because a step exceeded its timeout.</summary>
    TimedOut,

    /// <summary>Execution stopped with an explicitly uncertain or potentially partial outcome.</summary>
    OutcomeUnknown,

    /// <summary>The plan failed preflight integrity validation and no step ran.</summary>
    Rejected,

    /// <summary>Authorization denied the plan and no step ran.</summary>
    Denied
}

/// <summary>Typed outcome of one attempted plan step.</summary>
public enum PlanStepExecutionStatus
{
    /// <summary>The step completed and its outputs were verified.</summary>
    Succeeded,

    /// <summary>The step reported a known failure.</summary>
    Failed,

    /// <summary>The step completed but its result failed verification.</summary>
    VerificationFailed,

    /// <summary>The step exceeded its declared timeout before completion.</summary>
    TimedOut,

    /// <summary>The step was cancelled before completion.</summary>
    Cancelled,

    /// <summary>The step may have produced side effects and its final outcome is unknown.</summary>
    OutcomeUnknown
}

/// <summary>Verification state reported for one step result.</summary>
public enum PlanStepVerificationStatus
{
    /// <summary>Verification did not run because the step did not produce a successful result.</summary>
    NotRun,

    /// <summary>The result matched the declared output contract.</summary>
    Verified,

    /// <summary>The result did not match the declared output contract.</summary>
    Failed
}

/// <summary>Privacy-safe verification report for one step result.</summary>
/// <param name="Status">Verification state.</param>
/// <param name="Summary">Safe verification summary; never contains raw parameter or output values.</param>
/// <param name="ErrorCode">Stable verification failure code when failed.</param>
/// <param name="CheckedOutputCount">Number of output fields checked.</param>
public sealed record PlanStepVerification(
    PlanStepVerificationStatus Status,
    string Summary,
    string? ErrorCode = null,
    int CheckedOutputCount = 0);

/// <summary>Result of verifying one step's structured outputs against its capability contract.</summary>
/// <param name="Verified">True when verification succeeded.</param>
/// <param name="Summary">Privacy-safe verification summary.</param>
/// <param name="ErrorCode">Stable failure code when verification failed.</param>
public sealed record StepVerificationResult(
    bool Verified,
    string Summary,
    string? ErrorCode = null)
{
    /// <summary>Creates a successful verification result.</summary>
    /// <param name="summary">Safe summary.</param>
    /// <returns>Verified result.</returns>
    public static StepVerificationResult Success(string summary) =>
        new(true, summary);

    /// <summary>Creates a failed verification result.</summary>
    /// <param name="errorCode">Stable failure code.</param>
    /// <param name="summary">Safe summary.</param>
    /// <returns>Failed result.</returns>
    public static StepVerificationResult Failure(string errorCode, string summary) =>
        new(false, summary, errorCode);
}

/// <summary>
/// Verifies structured step outputs against the validated capability contract.
/// The default implementation checks declared output names and types; later adapter
/// layers may supply stronger capability-specific verification.
/// </summary>
public interface IPlanStepVerifier
{
    /// <summary>Verifies the outputs returned by one successful capability step.</summary>
    /// <param name="step">Validated step and descriptor snapshot.</param>
    /// <param name="outputs">Structured output values.</param>
    /// <returns>Verification outcome.</returns>
    StepVerificationResult Verify(
        ValidatedPlanStep step,
        IReadOnlyDictionary<string, PlanParameterValue> outputs);
}

/// <summary>Progress stages emitted during plan execution. Messages never contain parameter values.</summary>
public enum PlanProgressStage
{
    /// <summary>Execution passed preflight and authorization and is starting.</summary>
    Started,

    /// <summary>A step is about to run.</summary>
    StepStarted,

    /// <summary>A step completed and was verified.</summary>
    StepSucceeded,

    /// <summary>A step reported a known failure.</summary>
    StepFailed,

    /// <summary>A step exceeded its timeout.</summary>
    StepTimedOut,

    /// <summary>A step was cancelled.</summary>
    StepCancelled,

    /// <summary>A step may have side effects and its outcome is unknown.</summary>
    StepOutcomeUnknown,

    /// <summary>A step completed but failed output verification.</summary>
    StepVerificationFailed,

    /// <summary>Execution finished and no further progress is expected.</summary>
    Completed
}

/// <summary>One privacy-safe progress update emitted by the plan executor.</summary>
/// <param name="PlanHash">Canonical hash of the executing plan.</param>
/// <param name="Stage">Progress stage.</param>
/// <param name="ExecutionOrder">One-based step order when the update belongs to a step.</param>
/// <param name="CapabilityId">Capability identifier when the update belongs to a step.</param>
/// <param name="Message">Safe status text; never contains parameter values.</param>
public sealed record PlanExecutionProgress(
    string PlanHash,
    PlanProgressStage Stage,
    int? ExecutionOrder,
    string? CapabilityId,
    string Message);

/// <summary>Structured result of one attempted step.</summary>
/// <param name="StepId">Step identifier.</param>
/// <param name="ExecutionOrder">One-based execution order.</param>
/// <param name="CapabilityId">Capability identifier.</param>
/// <param name="CapabilityVersion">Capability version.</param>
/// <param name="Risk">Capability risk tier.</param>
/// <param name="IsIdempotent">Whether the capability is declared idempotent.</param>
/// <param name="Status">Step outcome.</param>
/// <param name="Outputs">Verified outputs when succeeded; otherwise empty.</param>
/// <param name="ErrorCode">Stable safe error code when applicable.</param>
/// <param name="Message">Safe message; never contains raw parameter or exception content.</param>
/// <param name="Duration">Observed step duration.</param>
/// <param name="Verification">Verification report.</param>
public sealed record PlanStepExecutionResult(
    string StepId,
    int ExecutionOrder,
    string CapabilityId,
    string CapabilityVersion,
    CapabilityRiskLevel Risk,
    bool IsIdempotent,
    PlanStepExecutionStatus Status,
    IReadOnlyDictionary<string, PlanParameterValue> Outputs,
    string? ErrorCode,
    string Message,
    TimeSpan Duration,
    PlanStepVerification Verification);

/// <summary>Typed result of one plan execution request.</summary>
/// <param name="Status">Overall outcome.</param>
/// <param name="PlanHash">Canonical hash of the validated plan.</param>
/// <param name="CorrelationId">Correlation identifier used for progress and audit events.</param>
/// <param name="ErrorCode">Stable safe error code when not successful.</param>
/// <param name="Message">Safe summary message.</param>
/// <param name="Steps">Attempted step results in execution order.</param>
/// <param name="PlannedStepCount">Total number of steps in the validated plan.</param>
/// <param name="Duration">Total observed duration.</param>
/// <param name="IsRetrySafe">
/// True when retrying the plan would not duplicate an unsuccessful or completed
/// non-idempotent side effect.
/// </param>
/// <param name="Authorization">Authorization decision when authorization was reached.</param>
public sealed record PlanExecutionResult(
    PlanExecutionStatus Status,
    string PlanHash,
    string CorrelationId,
    string? ErrorCode,
    string Message,
    IReadOnlyList<PlanStepExecutionResult> Steps,
    int PlannedStepCount,
    TimeSpan Duration,
    bool IsRetrySafe,
    PlanAuthorizationDecision? Authorization);

/// <summary>Request to execute a validated plan through the authorized executor gate.</summary>
/// <param name="Plan">Canonical plan produced by preflight validation.</param>
/// <param name="PrincipalId">Principal requesting execution.</param>
/// <param name="CorrelationId">Optional audit correlation identifier; generated when absent.</param>
/// <param name="ConfirmationToken">Optional opaque confirmation token for authorizers that require it.</param>
/// <param name="Context">Optional non-secret authorization context.</param>
public sealed record PlanExecutionRequest(
    ValidatedPlan Plan,
    string PrincipalId,
    string? CorrelationId = null,
    string? ConfirmationToken = null,
    IReadOnlyDictionary<string, string>? Context = null);

/// <summary>Request passed to a bound capability implementation for one validated step.</summary>
/// <param name="StepId">Step identifier.</param>
/// <param name="CapabilityId">Capability identifier.</param>
/// <param name="CapabilityVersion">Capability version.</param>
/// <param name="PlanHash">Canonical hash of the containing plan.</param>
/// <param name="CorrelationId">Audit correlation identifier.</param>
/// <param name="PrincipalId">Authorized principal identifier.</param>
/// <param name="Parameters">Validated typed parameters.</param>
public sealed record CapabilityStepRequest(
    string StepId,
    string CapabilityId,
    string CapabilityVersion,
    string PlanHash,
    string CorrelationId,
    string PrincipalId,
    IReadOnlyDictionary<string, PlanParameterValue> Parameters);

/// <summary>Disposition reported by a capability implementation for one step.</summary>
public enum CapabilityStepDisposition
{
    /// <summary>The step completed and produced structured outputs for verification.</summary>
    Succeeded,

    /// <summary>The step reported a known failure without uncertain side effects.</summary>
    Failed,

    /// <summary>The step may have produced side effects and its outcome is uncertain.</summary>
    OutcomeUnknown
}

/// <summary>Result returned by a capability implementation for one step.</summary>
public sealed record CapabilityStepResult
{
    /// <summary>Disposition reported by the implementation.</summary>
    public required CapabilityStepDisposition Disposition { get; init; }

    /// <summary>Structured outputs; validated and verified only for success dispositions.</summary>
    public IReadOnlyDictionary<string, PlanParameterValue> Outputs { get; init; } =
        new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);

    /// <summary>Optional stable error code.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Optional safe message; raw exception details must never be included.</summary>
    public string? Message { get; init; }

    /// <summary>Creates a successful capability result.</summary>
    /// <param name="outputs">Structured outputs.</param>
    /// <param name="message">Optional safe message.</param>
    /// <returns>Successful result.</returns>
    public static CapabilityStepResult Succeeded(
        IReadOnlyDictionary<string, PlanParameterValue> outputs,
        string? message = null)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        return new CapabilityStepResult
        {
            Disposition = CapabilityStepDisposition.Succeeded,
            Outputs = outputs,
            Message = message
        };
    }

    /// <summary>Creates a known failure capability result.</summary>
    /// <param name="errorCode">Stable error code.</param>
    /// <param name="message">Optional safe message.</param>
    /// <returns>Failed result.</returns>
    public static CapabilityStepResult Failed(string? errorCode = null, string? message = null) =>
        new()
        {
            Disposition = CapabilityStepDisposition.Failed,
            ErrorCode = errorCode,
            Message = message
        };

    /// <summary>Creates an uncertain-outcome capability result.</summary>
    /// <param name="errorCode">Stable error code.</param>
    /// <param name="message">Optional safe message.</param>
    /// <returns>Unknown-outcome result.</returns>
    public static CapabilityStepResult OutcomeUnknown(string? errorCode = null, string? message = null) =>
        new()
        {
            Disposition = CapabilityStepDisposition.OutcomeUnknown,
            ErrorCode = errorCode,
            Message = message
        };
}

/// <summary>
/// Capability implementation port. Real Windows and PowerShell-backed adapters are
/// delivered by F08/F09; implementations perform only their declared operation and
/// never decide authorization, policy or plan validation.
/// </summary>
public interface ICapabilityImplementation
{
    /// <summary>Capability identifier implemented by this adapter.</summary>
    string CapabilityId { get; }

    /// <summary>Capability version implemented by this adapter.</summary>
    string CapabilityVersion { get; }

    /// <summary>Executes one already-validated and already-authorized capability step.</summary>
    /// <param name="request">Validated step request.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Structured step result.</returns>
    Task<CapabilityStepResult> ExecuteAsync(
        CapabilityStepRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Looks up a bound implementation for an exact capability identifier and version.</summary>
public interface ICapabilityImplementationLookup
{
    /// <summary>Finds an implementation matching the exact capability identifier and version.</summary>
    /// <param name="capabilityId">Capability identifier.</param>
    /// <param name="capabilityVersion">Capability version.</param>
    /// <returns>The implementation, or <see langword="null"/> when no implementation is bound.</returns>
    ICapabilityImplementation? Find(string capabilityId, string capabilityVersion);
}
