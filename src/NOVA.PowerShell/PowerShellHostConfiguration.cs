using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

/// <summary>Typed parameter declaration for one approved PowerShell function.</summary>
/// <param name="Name">Parameter name matching the PowerShell function parameter.</param>
/// <param name="Kind">Supported typed value kind.</param>
/// <param name="Required">True when callers must provide the parameter.</param>
/// <param name="MinimumStringLength">Minimum string length when <paramref name="Kind"/> is string.</param>
/// <param name="MaximumStringLength">Maximum string length when <paramref name="Kind"/> is string.</param>
/// <param name="MinimumIntegerValue">Minimum integer value when <paramref name="Kind"/> is integer.</param>
/// <param name="MaximumIntegerValue">Maximum integer value when <paramref name="Kind"/> is integer.</param>
public sealed record ApprovedPowerShellParameter(
    string Name,
    PowerShellValueKind Kind,
    bool Required = false,
    int MinimumStringLength = 0,
    int MaximumStringLength = PowerShellHostContract.MaxStringLength,
    long MinimumIntegerValue = int.MinValue,
    long MaximumIntegerValue = int.MaxValue);

/// <summary>Declared structured output field for one approved PowerShell function.</summary>
/// <param name="Name">JSON property name in the function's structured output object.</param>
/// <param name="Kind">Expected typed value kind.</param>
/// <param name="Required">True when the field must be present.</param>
/// <param name="MaximumStringLength">Maximum string length when <paramref name="Kind"/> is string.</param>
public sealed record ApprovedPowerShellOutputField(
    string Name,
    PowerShellValueKind Kind,
    bool Required = true,
    int MaximumStringLength = PowerShellHostContract.MaxStringLength);

/// <summary>One approved, schema-validated PowerShell function.</summary>
/// <param name="FunctionId">Function name exported by the approved module.</param>
/// <param name="Parameters">Declared typed input parameters.</param>
/// <param name="Outputs">Declared structured output fields validated host-side on success.</param>
public sealed record ApprovedPowerShellFunction(
    string FunctionId,
    IReadOnlyList<ApprovedPowerShellParameter> Parameters,
    IReadOnlyList<ApprovedPowerShellOutputField> Outputs);

/// <summary>Integrity-pinned approved PowerShell module and its callable functions.</summary>
/// <param name="ModuleId">Stable lower-case identifier used to resolve the module.</param>
/// <param name="ModuleVersion">Declared semantic module version.</param>
/// <param name="ModuleDirectory">Absolute path of the reviewed module directory.</param>
/// <param name="ManifestFileName">Simple file name of the module manifest inside the directory.</param>
/// <param name="ScriptFileName">Simple file name of the root module script inside the directory.</param>
/// <param name="ManifestSha256">Expected SHA-256 of the manifest file.</param>
/// <param name="ScriptSha256">Expected SHA-256 of the root module script.</param>
/// <param name="Functions">Non-empty allowlist of approved functions.</param>
public sealed record ApprovedPowerShellModule(
    string ModuleId,
    string ModuleVersion,
    string ModuleDirectory,
    string ManifestFileName,
    string ScriptFileName,
    string ManifestSha256,
    string ScriptSha256,
    IReadOnlyList<ApprovedPowerShellFunction> Functions);

/// <summary>Bounded configuration for a <see cref="PowerShellHost"/> instance.</summary>
public sealed class PowerShellHostOptions
{
    /// <summary>Full path of the approved PowerShell executable; null resolves NOVA_PWSH or PATH.</summary>
    public string? PowerShellExecutablePath { get; init; }

    /// <summary>Full path of the approved worker script; null uses the packaged worker asset.</summary>
    public string? WorkerScriptPath { get; init; }

    /// <summary>Optional expected SHA-256 of the worker script; null pins the hash at construction.</summary>
    public string? WorkerScriptSha256 { get; init; }

    /// <summary>Directory used as TEMP/TMP and working directory for workers; null uses a hosted subdirectory under %LOCALAPPDATA%\NOVA.</summary>
    public string? ScratchDirectoryPath { get; init; }

    /// <summary>Required exact PowerShell version; null accepts any PowerShell 7 Core runtime.</summary>
    public string? RequiredPowerShellVersion { get; init; } = PowerShellHostContract.TargetPowerShellVersion;

    /// <summary>Maximum concurrent invocations and retained worker processes (1-8).</summary>
    public int MaxWorkers { get; init; } = 2;

    /// <summary>Maximum waiting requests before new requests are rejected (1-128).</summary>
    public int QueueCapacity { get; init; } = 16;

    /// <summary>Default invocation timeout in milliseconds (100-300000).</summary>
    public int DefaultTimeoutMilliseconds { get; init; } = 30000;

    /// <summary>Worker ready handshake deadline in milliseconds (1000-30000).</summary>
    public int WorkerStartupTimeoutMilliseconds { get; init; } = 10000;

    /// <summary>Consecutive infrastructure failures that open the circuit breaker (1-10).</summary>
    public int CircuitFailureThreshold { get; init; } = 3;

    /// <summary>Circuit-breaker cooldown in seconds (1-300).</summary>
    public int CircuitCooldownSeconds { get; init; } = 10;
}

/// <summary>Thrown when host options or approved module descriptors are invalid.</summary>
public sealed class PowerShellHostConfigurationException : Exception
{
    /// <summary>Creates a configuration exception with a safe message.</summary>
    /// <param name="message">Safe configuration error description.</param>
    public PowerShellHostConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>Creates a configuration exception with a safe message and inner exception.</summary>
    /// <param name="message">Safe configuration error description.</param>
    /// <param name="innerException">Underlying exception.</param>
    public PowerShellHostConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
