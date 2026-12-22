using System.Runtime.InteropServices;

namespace NOVA.Contracts.Capabilities;

/// <summary>
/// Version constants and safety limits for declarative capability metadata and manifests.
/// </summary>
public static class CapabilityContract
{
    /// <summary>Schema version accepted for capability manifest documents.</summary>
    public const string CurrentManifestSchemaVersion = "1";

    /// <summary>Schema version stamped on capability registry snapshots.</summary>
    public const string RegistrySchemaVersion = "1";

    /// <summary>Maximum size in bytes of one capability manifest file.</summary>
    public const int MaxManifestBytes = 262_144;

    /// <summary>Maximum number of capability entries in one manifest.</summary>
    public const int MaxCapabilitiesPerManifest = 100;

    /// <summary>Maximum number of manifest files scanned during one load.</summary>
    public const int MaxManifestFiles = 100;

    /// <summary>Maximum total number of registered capabilities.</summary>
    public const int MaxTotalCapabilities = 500;

    /// <summary>Maximum declared input parameters per capability.</summary>
    public const int MaxInputsPerCapability = 30;

    /// <summary>Maximum declared output fields per capability.</summary>
    public const int MaxOutputsPerCapability = 30;

    /// <summary>Maximum permissions per capability.</summary>
    public const int MaxPermissionsPerCapability = 20;

    /// <summary>Maximum dependencies per capability.</summary>
    public const int MaxDependenciesPerCapability = 20;

    /// <summary>Maximum timeout declared for one capability, in seconds.</summary>
    public const int MaxTimeoutSeconds = 300;
}

/// <summary>Risk classification for a capability, matching NOVA's security risk tiers.</summary>
public enum CapabilityRiskLevel
{
    /// <summary>Read-only inspection with no user-visible side effects.</summary>
    ReadOnly,

    /// <summary>Low-impact write with easily reversible effects.</summary>
    LowImpactWrite,

    /// <summary>Moderate side effect such as moving data or changing settings.</summary>
    Moderate,

    /// <summary>High-impact side effect requiring exact preview and explicit confirmation.</summary>
    HighImpact,

    /// <summary>Restricted category that must remain disabled until a separate security design exists.</summary>
    Restricted
}

/// <summary>Kind of implementation that will eventually back a capability.</summary>
public enum CapabilityImplementationKind
{
    /// <summary>Implementation provided by a compiled .NET adapter.</summary>
    CSharp,

    /// <summary>Implementation provided by an approved PowerShell host module function.</summary>
    PowerShell,

    /// <summary>Implementation provided by a reviewed extension plugin.</summary>
    Plugin
}

/// <summary>Typed parameter and output field kinds supported by declarative capability metadata.</summary>
public enum CapabilityParameterType
{
    /// <summary>Text value.</summary>
    String,

    /// <summary>Boolean value.</summary>
    Boolean,

    /// <summary>32-bit integer value.</summary>
    Integer
}

/// <summary>Operating system family used for capability compatibility checks.</summary>
public enum CapabilityPlatform
{
    /// <summary>No platform restriction.</summary>
    Any,

    /// <summary>Windows.</summary>
    Windows,

    /// <summary>Linux.</summary>
    Linux,

    /// <summary>macOS.</summary>
    MacOS,

    /// <summary>Unknown platform; never valid in a manifest and matches only unrestricted capabilities.</summary>
    Unknown
}

/// <summary>Processor architecture used for capability compatibility checks.</summary>
public enum CapabilityArchitecture
{
    /// <summary>No architecture restriction.</summary>
    Any,

    /// <summary>32-bit x86.</summary>
    X86,

    /// <summary>64-bit x64.</summary>
    X64,

    /// <summary>64-bit ARM.</summary>
    Arm64,

    /// <summary>Unknown architecture; never valid in a manifest and matches only unrestricted capabilities.</summary>
    Unknown
}

/// <summary>
/// Description of the host environment used to decide whether a capability is compatible.
/// </summary>
/// <param name="Platform">Current operating system family.</param>
/// <param name="PlatformVersion">Current operating system version.</param>
/// <param name="Architecture">Current process architecture.</param>
public sealed record CapabilityRuntimeEnvironment(
    CapabilityPlatform Platform,
    Version PlatformVersion,
    CapabilityArchitecture Architecture)
{
    /// <summary>Environment detected for the current process.</summary>
    public static CapabilityRuntimeEnvironment Current { get; } = DetectCurrent();

    private static CapabilityRuntimeEnvironment DetectCurrent()
    {
        var platform = CapabilityPlatform.Unknown;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            platform = CapabilityPlatform.Windows;
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            platform = CapabilityPlatform.Linux;
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            platform = CapabilityPlatform.MacOS;
        }

        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.X86 => CapabilityArchitecture.X86,
            System.Runtime.InteropServices.Architecture.X64 => CapabilityArchitecture.X64,
            System.Runtime.InteropServices.Architecture.Arm64 => CapabilityArchitecture.Arm64,
            _ => CapabilityArchitecture.Unknown
        };

        return new CapabilityRuntimeEnvironment(platform, Environment.OSVersion.Version, architecture);
    }
}

/// <summary>Platform, minimum version and architecture requirements declared by a capability.</summary>
/// <param name="Platform">Required platform family, or <see cref="CapabilityPlatform.Any"/>.</param>
/// <param name="MinimumPlatformVersion">Minimum platform version, or <c>null</c> for no version floor.</param>
/// <param name="Architecture">Required architecture, or <see cref="CapabilityArchitecture.Any"/>.</param>
public sealed record CapabilityCompatibilityRequirement(
    CapabilityPlatform Platform = CapabilityPlatform.Any,
    Version? MinimumPlatformVersion = null,
    CapabilityArchitecture Architecture = CapabilityArchitecture.Any)
{
    /// <summary>Requirement with no platform, version or architecture restriction.</summary>
    public static CapabilityCompatibilityRequirement Any { get; } = new();
}

/// <summary>Typed input parameter declared by a capability.</summary>
/// <param name="Name">Parameter name used in declarative plan steps.</param>
/// <param name="Type">Value type.</param>
/// <param name="Required">Whether a value must be supplied.</param>
/// <param name="Description">Short description of the parameter.</param>
/// <param name="MinimumLength">Minimum string length, when applicable.</param>
/// <param name="MaximumLength">Maximum string length, when applicable.</param>
/// <param name="Minimum">Minimum integer value, when applicable.</param>
/// <param name="Maximum">Maximum integer value, when applicable.</param>
public sealed record CapabilityParameterDescriptor(
    string Name,
    CapabilityParameterType Type,
    bool Required,
    string Description = "",
    int? MinimumLength = null,
    int? MaximumLength = null,
    int? Minimum = null,
    int? Maximum = null);

/// <summary>Typed output field declared by a capability.</summary>
/// <param name="Name">Output field name.</param>
/// <param name="Type">Value type.</param>
/// <param name="Description">Short description of the output field.</param>
public sealed record CapabilityOutputFieldDescriptor(
    string Name,
    CapabilityParameterType Type,
    string Description = "");

/// <summary>
/// Complete declarative metadata for one capability. Metadata never executes anything;
/// it describes the operation so later planning, authorization and execution layers can
/// resolve only registered, enabled and compatible capabilities.
/// </summary>
public sealed record CapabilityDescriptor
{
    /// <summary>Stable capability identifier, for example <c>system.info.read</c>.</summary>
    public required string Id { get; init; }

    /// <summary>Version of this capability definition.</summary>
    public required string Version { get; init; }

    /// <summary>Short user-facing display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>User-facing description of what the capability does.</summary>
    public required string Description { get; init; }

    /// <summary>Grouping category such as Applications, Files or System.</summary>
    public required string Category { get; init; }

    /// <summary>Declared typed input parameters.</summary>
    public IReadOnlyList<CapabilityParameterDescriptor> Inputs { get; init; } =
        Array.Empty<CapabilityParameterDescriptor>();

    /// <summary>Declared typed output fields.</summary>
    public IReadOnlyList<CapabilityOutputFieldDescriptor> Outputs { get; init; } =
        Array.Empty<CapabilityOutputFieldDescriptor>();

    /// <summary>Permissions that must be granted before the capability may run.</summary>
    public IReadOnlyList<string> RequiredPermissions { get; init; } = Array.Empty<string>();

    /// <summary>Risk classification used by authorization and confirmation policy.</summary>
    public CapabilityRiskLevel Risk { get; init; } = CapabilityRiskLevel.ReadOnly;

    /// <summary>Whether side effects require explicit confirmation before execution.</summary>
    public bool RequiresConfirmation { get; init; }

    /// <summary>Whether repeating the same operation with the same inputs is harmless.</summary>
    public bool IsIdempotent { get; init; } = true;

    /// <summary>Whether the eventual implementation must support cooperative cancellation.</summary>
    public bool SupportsCancellation { get; init; } = true;

    /// <summary>Maximum allowed run time in seconds before the operation times out.</summary>
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>Kind of implementation that will back the capability.</summary>
    public CapabilityImplementationKind ImplementationKind { get; init; } = CapabilityImplementationKind.CSharp;

    /// <summary>Safe logical identifier of the implementation. Never a command line or script path.</summary>
    public required string ImplementationReference { get; init; }

    /// <summary>Capability identifiers that must be available for this capability to resolve.</summary>
    public IReadOnlyList<string> Dependencies { get; init; } = Array.Empty<string>();

    /// <summary>Platform, version and architecture compatibility requirement.</summary>
    public CapabilityCompatibilityRequirement Compatibility { get; init; } = CapabilityCompatibilityRequirement.Any;

    /// <summary>How a later executor will verify that the operation succeeded.</summary>
    public required string VerificationStrategy { get; init; }
}

/// <summary>One registered capability and the provenance of its metadata.</summary>
/// <param name="Descriptor">Declarative capability metadata.</param>
/// <param name="IsEnabled">Whether resolution may return this capability.</param>
/// <param name="Source">Provenance such as <c>built-in</c> or an accepted manifest file name.</param>
public sealed record CapabilityRegistration(
    CapabilityDescriptor Descriptor,
    bool IsEnabled,
    string Source);

/// <summary>Outcome of asking the registry to resolve a capability.</summary>
public enum CapabilityResolutionStatus
{
    /// <summary>The capability is registered, enabled, compatible and has available dependencies.</summary>
    Resolved,

    /// <summary>No capability with the requested identifier is registered.</summary>
    NotFound,

    /// <summary>The capability is registered but disabled.</summary>
    Disabled,

    /// <summary>The requested version does not match the registered capability version.</summary>
    VersionMismatch,

    /// <summary>The capability is not compatible with this device or a dependency is unavailable.</summary>
    Incompatible
}

/// <summary>Result of resolving a capability against the registry.</summary>
/// <param name="Status">Resolution outcome.</param>
/// <param name="CapabilityId">Requested capability identifier.</param>
/// <param name="RequestedVersion">Requested version, or <c>null</c> for the registered version.</param>
/// <param name="Descriptor">Resolved metadata only when <see cref="Status"/> is <see cref="CapabilityResolutionStatus.Resolved"/>.</param>
/// <param name="ReasonCode">Stable machine-readable reason code.</param>
/// <param name="Message">Short safe explanation for display or diagnostics.</param>
public sealed record CapabilityResolutionResult(
    CapabilityResolutionStatus Status,
    string CapabilityId,
    string? RequestedVersion,
    CapabilityDescriptor? Descriptor,
    string ReasonCode,
    string Message)
{
    /// <summary>True only when the capability resolved to usable metadata.</summary>
    public bool IsResolved =>
        Status == CapabilityResolutionStatus.Resolved && Descriptor is not null;
}

/// <summary>Severity of a manifest or registry diagnostic.</summary>
public enum CapabilityManifestIssueSeverity
{
    /// <summary>Non-fatal diagnostic.</summary>
    Warning,

    /// <summary>Fatal validation problem that rejected the affected metadata.</summary>
    Error
}

/// <summary>One privacy-safe diagnostic produced while loading capability metadata.</summary>
/// <param name="Code">Stable issue code.</param>
/// <param name="Severity">Issue severity.</param>
/// <param name="Source">Source name such as a manifest file name or <c>built-in</c>.</param>
/// <param name="Message">Safe message that never embeds raw manifest content.</param>
/// <param name="CapabilityId">Validated capability identifier when known.</param>
public sealed record CapabilityManifestIssue(
    string Code,
    CapabilityManifestIssueSeverity Severity,
    string Source,
    string Message,
    string? CapabilityId = null);

/// <summary>Outcome of loading built-in metadata and declarative manifests.</summary>
/// <param name="Success">True when no error-level issues were produced.</param>
/// <param name="BuiltInCount">Number of built-in capability entries.</param>
/// <param name="ManifestCapabilityCount">Number of capability entries accepted from manifests.</param>
/// <param name="RegisteredCount">Total registered capability entries.</param>
/// <param name="DisabledCount">Number of registered entries that are disabled.</param>
/// <param name="RejectedManifestCount">Number of manifest files rejected during loading.</param>
/// <param name="Issues">All warnings and errors produced during loading.</param>
/// <param name="Message">Short summary safe for display.</param>
public sealed record CapabilityRegistryLoadResult(
    bool Success,
    int BuiltInCount,
    int ManifestCapabilityCount,
    int RegisteredCount,
    int DisabledCount,
    int RejectedManifestCount,
    IReadOnlyList<CapabilityManifestIssue> Issues,
    string Message);

/// <summary>Immutable view of registry entries and diagnostics.</summary>
/// <param name="SchemaVersion">Snapshot schema version.</param>
/// <param name="ManifestDirectory">Directory scanned for declarative manifests.</param>
/// <param name="LoadedUtc">Time the snapshot was produced.</param>
/// <param name="Entries">Registered capabilities ordered by identifier.</param>
/// <param name="Issues">Diagnostics from the most recent load.</param>
public sealed record CapabilityRegistrySnapshot(
    string SchemaVersion,
    string ManifestDirectory,
    DateTimeOffset LoadedUtc,
    IReadOnlyList<CapabilityRegistration> Entries,
    IReadOnlyList<CapabilityManifestIssue> Issues);

/// <summary>
/// Read-only capability lookup and declarative manifest loading service. It resolves
/// metadata only and exposes no execution or process-launch capability.
/// </summary>
public interface ICapabilityRegistry
{
    /// <summary>Directory scanned for declarative capability manifests.</summary>
    string ManifestDirectory { get; }

    /// <summary>Runtime environment used for compatibility checks.</summary>
    CapabilityRuntimeEnvironment Environment { get; }

    /// <summary>
    /// Resolves registered metadata. Only a registered, enabled, compatible capability
    /// whose dependencies are likewise available resolves successfully.
    /// </summary>
    /// <param name="capabilityId">Capability identifier to resolve.</param>
    /// <param name="version">Optional exact version to require.</param>
    /// <returns>The resolution outcome.</returns>
    CapabilityResolutionResult Resolve(string capabilityId, string? version = null);

    /// <summary>Returns the current immutable registry snapshot.</summary>
    /// <returns>Registry snapshot.</returns>
    CapabilityRegistrySnapshot GetSnapshot();

    /// <summary>
    /// Reloads built-in metadata and declarative manifests from
    /// <see cref="ManifestDirectory"/>, replacing the previous snapshot atomically.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The load outcome.</returns>
    Task<CapabilityRegistryLoadResult> LoadManifestsAsync(CancellationToken cancellationToken = default);
}
