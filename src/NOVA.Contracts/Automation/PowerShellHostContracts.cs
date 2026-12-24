using System.Text.Json;
using NOVA.Contracts.Activity;

namespace NOVA.Contracts.Automation;

/// <summary>Version and size limits shared by the PowerShell automation host protocol.</summary>
public static class PowerShellHostContract
{
    /// <summary>Current contract schema version text.</summary>
    public const string CurrentSchemaVersion = "1";

    /// <summary>Version of the worker request/response protocol.</summary>
    public const int ProtocolVersion = 1;

    /// <summary>Approved production PowerShell runtime version selected by ADR-0002.</summary>
    public const string TargetPowerShellVersion = "7.6.11";

    /// <summary>Maximum UTF-8 byte length of one protocol line.</summary>
    public const int MaxProtocolLineBytes = 65536;

    /// <summary>Maximum length of a module or correlation identifier.</summary>
    public const int MaxIdentifierLength = 100;

    /// <summary>Maximum length of an approved PowerShell function name.</summary>
    public const int MaxFunctionNameLength = 64;

    /// <summary>Maximum length of a correlation identifier.</summary>
    public const int MaxCorrelationIdLength = 64;

    /// <summary>Maximum number of approved functions in one module.</summary>
    public const int MaxFunctions = 64;

    /// <summary>Maximum number of typed parameters in one invocation request.</summary>
    public const int MaxParameters = 32;

    /// <summary>Maximum length of a string parameter or output value.</summary>
    public const int MaxStringLength = 4096;

    /// <summary>Maximum number of safe warning strings in a host result.</summary>
    public const int MaxWarnings = 16;

    /// <summary>Maximum length of one safe warning string.</summary>
    public const int MaxWarningLength = 200;

    /// <summary>Minimum allowed request timeout in milliseconds.</summary>
    public const int MinTimeoutMilliseconds = 100;

    /// <summary>Maximum allowed request timeout in milliseconds.</summary>
    public const int MaxTimeoutMilliseconds = 300000;

    /// <summary>Maximum number of worker processes managed by one host.</summary>
    public const int MaxWorkers = 8;

    /// <summary>Maximum number of requests waiting for a worker slot.</summary>
    public const int MaxQueueCapacity = 128;

    /// <summary>Minimum allowed worker startup timeout in milliseconds.</summary>
    public const int MinWorkerStartupTimeoutMilliseconds = 1000;

    /// <summary>Maximum allowed worker startup timeout in milliseconds.</summary>
    public const int MaxWorkerStartupTimeoutMilliseconds = 30000;

    /// <summary>Minimum consecutive infrastructure failures before the circuit opens.</summary>
    public const int MinCircuitFailureThreshold = 1;

    /// <summary>Maximum consecutive infrastructure failures before the circuit opens.</summary>
    public const int MaxCircuitFailureThreshold = 10;

    /// <summary>Minimum circuit cooldown in seconds.</summary>
    public const int MinCircuitCooldownSeconds = 1;

    /// <summary>Maximum circuit cooldown in seconds.</summary>
    public const int MaxCircuitCooldownSeconds = 300;

    /// <summary>Maximum size of an approved module manifest or script file.</summary>
    public const int MaxModuleFileBytes = 262144;

    /// <summary>Maximum UTF-8 size of the per-worker approved module configuration passed at startup.</summary>
    public const int MaxWorkerConfigurationBytes = 16384;
}

/// <summary>Typed parameter and output value kinds supported by the host protocol.</summary>
public enum PowerShellValueKind
{
    /// <summary>Bounded UTF-16 string value.</summary>
    String,

    /// <summary>Signed 64-bit integer value.</summary>
    Integer,

    /// <summary>Boolean value.</summary>
    Boolean
}

/// <summary>Typed parameter value sent to an approved PowerShell function.</summary>
public sealed record PowerShellParameterValue
{
    private PowerShellParameterValue(
        PowerShellValueKind kind,
        string? stringValue,
        long integerValue,
        bool booleanValue)
    {
        Kind = kind;
        StringValue = stringValue;
        IntegerValue = integerValue;
        BooleanValue = booleanValue;
    }

    /// <summary>Kind of value carried by this instance.</summary>
    public PowerShellValueKind Kind { get; }

    /// <summary>String value when <see cref="Kind"/> is <see cref="PowerShellValueKind.String"/>.</summary>
    public string? StringValue { get; }

    /// <summary>Integer value when <see cref="Kind"/> is <see cref="PowerShellValueKind.Integer"/>.</summary>
    public long IntegerValue { get; }

    /// <summary>Boolean value when <see cref="Kind"/> is <see cref="PowerShellValueKind.Boolean"/>.</summary>
    public bool BooleanValue { get; }

    /// <summary>Creates a string value.</summary>
    /// <param name="value">String content; may be empty when the function contract allows it.</param>
    /// <returns>Typed string parameter value.</returns>
    public static PowerShellParameterValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new PowerShellParameterValue(PowerShellValueKind.String, value, 0, false);
    }

    /// <summary>Creates an integer value.</summary>
    /// <param name="value">Signed 64-bit integer.</param>
    /// <returns>Typed integer parameter value.</returns>
    public static PowerShellParameterValue FromInteger(long value) =>
        new(PowerShellValueKind.Integer, null, value, false);

    /// <summary>Creates a boolean value.</summary>
    /// <param name="value">Boolean content.</param>
    /// <returns>Typed boolean parameter value.</returns>
    public static PowerShellParameterValue FromBoolean(bool value) =>
        new(PowerShellValueKind.Boolean, null, 0, value);
}

/// <summary>
/// Request to invoke one approved module function with typed parameters. Raw command
/// or script text is intentionally not representable by this contract.
/// </summary>
/// <param name="ModuleId">Registered approved module identifier.</param>
/// <param name="FunctionId">Registered approved function name.</param>
/// <param name="Parameters">Named typed parameters validated against the approved function schema.</param>
/// <param name="TimeoutMilliseconds">Optional requested timeout within host limits; null uses the host default.</param>
/// <param name="CorrelationId">Optional correlation identifier; generated when absent.</param>
public sealed record PowerShellInvocationRequest(
    string ModuleId,
    string FunctionId,
    IReadOnlyDictionary<string, PowerShellParameterValue> Parameters,
    int? TimeoutMilliseconds = null,
    string? CorrelationId = null);

/// <summary>Typed outcome of one host invocation.</summary>
public enum PowerShellInvocationStatus
{
    /// <summary>The approved function completed and its structured output passed validation.</summary>
    Succeeded,

    /// <summary>The approved function or host infrastructure failed.</summary>
    Failed,

    /// <summary>The request, module, function, parameters or host policy rejected the invocation.</summary>
    Rejected,

    /// <summary>The caller cancelled the invocation; side effects may be uncertain.</summary>
    Cancelled,

    /// <summary>The invocation exceeded its deadline; the worker was recycled and side effects may be uncertain.</summary>
    TimedOut
}

/// <summary>Privacy-safe structured result of one host invocation.</summary>
/// <param name="SchemaVersion">Contract schema version text.</param>
/// <param name="CorrelationId">Correlation identifier for the request.</param>
/// <param name="Status">Typed outcome.</param>
/// <param name="Data">Validated structured data when successful; otherwise null.</param>
/// <param name="Warnings">Safe redacted warning summaries; never raw function warning content.</param>
/// <param name="ErrorCode">Stable safe error code when not successful.</param>
/// <param name="SafeMessage">Safe bounded summary that never includes raw values or exception content.</param>
/// <param name="StartedUtc">UTC start time.</param>
/// <param name="DurationMs">Observed duration in milliseconds.</param>
/// <param name="ModuleId">Approved module identifier.</param>
/// <param name="ModuleVersion">Approved module version.</param>
/// <param name="FunctionId">Approved function name.</param>
/// <param name="OutcomeUncertain">True when cancelled/timed out/crashed after a side effect may have occurred.</param>
/// <param name="IsRetrySafe">True only when no uncertain side effect was possible or the function is proven idempotent.</param>
public sealed record PowerShellInvocationResult(
    string SchemaVersion,
    string CorrelationId,
    PowerShellInvocationStatus Status,
    JsonElement? Data,
    IReadOnlyList<string> Warnings,
    string? ErrorCode,
    string SafeMessage,
    DateTimeOffset StartedUtc,
    double DurationMs,
    string ModuleId,
    string ModuleVersion,
    string FunctionId,
    bool OutcomeUncertain,
    bool IsRetrySafe);

/// <summary>Circuit-breaker state of a PowerShell host.</summary>
public enum PowerShellHostCircuitState
{
    /// <summary>Normal operation; requests may start workers.</summary>
    Closed,

    /// <summary>Recent infrastructure failures opened the circuit until the cooldown elapses.</summary>
    Open,

    /// <summary>The cooldown elapsed and one probe request may close the circuit.</summary>
    HalfOpen
}

/// <summary>Read-only health and bounded-resource snapshot of a PowerShell host.</summary>
/// <param name="CircuitState">Current circuit-breaker state.</param>
/// <param name="MaxWorkers">Configured maximum concurrent invocations/workers.</param>
/// <param name="RunningWorkers">Live worker processes currently retained.</param>
/// <param name="BusyWorkers">Worker processes currently serving an invocation.</param>
/// <param name="QueuedRequests">Requests currently waiting for a worker slot.</param>
/// <param name="PeakConcurrentInvocations">Highest observed concurrent invocation count.</param>
/// <param name="TotalInvocations">Total invocation attempts accepted by the host.</param>
/// <param name="SucceededInvocations">Invocations that succeeded.</param>
/// <param name="FailedInvocations">Invocations that failed, timed out, were cancelled or crashed.</param>
/// <param name="RejectedInvocations">Invocations rejected before or during validation.</param>
/// <param name="TotalWorkerStarts">Total worker process start attempts.</param>
/// <param name="WorkerRecycleCount">Workers killed or recycled after failure, timeout or cancellation.</param>
/// <param name="ConsecutiveInfrastructureFailures">Current consecutive worker failure count.</param>
/// <param name="CircuitOpenUntilUtc">UTC time until which an open circuit rejects new requests.</param>
public sealed record PowerShellHostHealth(
    PowerShellHostCircuitState CircuitState,
    int MaxWorkers,
    int RunningWorkers,
    int BusyWorkers,
    int QueuedRequests,
    int PeakConcurrentInvocations,
    long TotalInvocations,
    long SucceededInvocations,
    long FailedInvocations,
    long RejectedInvocations,
    long TotalWorkerStarts,
    long WorkerRecycleCount,
    int ConsecutiveInfrastructureFailures,
    DateTimeOffset? CircuitOpenUntilUtc);

/// <summary>
/// Execution-runtime port for invoking approved PowerShell module functions. It is
/// called only by approved adapters after NOVA validation and authorization.
/// </summary>
public interface IPowerShellHost : IAsyncDisposable
{
    /// <summary>Invokes one approved module function with typed parameters.</summary>
    /// <param name="request">Approved module, function, typed parameters and optional deadline.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Typed privacy-safe result; failures and cancellation are returned rather than thrown.</returns>
    Task<PowerShellInvocationResult> InvokeAsync(
        PowerShellInvocationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Returns a snapshot of host health and resource usage.</summary>
    /// <returns>Current bounded resource and circuit-breaker snapshot.</returns>
    PowerShellHostHealth GetHealth();
}

/// <summary>Optional privacy-safe activity/audit sink used by the PowerShell host.</summary>
public interface IPowerShellHostAuditSink
{
    /// <summary>Records one redacted host lifecycle or invocation event.</summary>
    /// <param name="draft">Privacy-safe activity draft containing no parameters, outputs or diagnostics.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Record task.</returns>
    Task RecordAsync(ActivityEventDraft draft, CancellationToken cancellationToken = default);
}

