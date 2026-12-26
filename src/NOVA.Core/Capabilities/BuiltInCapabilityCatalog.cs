using NOVA.Contracts.Capabilities;

namespace NOVA.Core.Capabilities;

/// <summary>
/// Built-in declarative metadata for capabilities NOVA intends to support. These
/// entries are metadata only; binding implementations and running them belongs to
/// the planning, authorization and adapter layers.
/// </summary>
internal static class BuiltInCapabilityCatalog
{
    /// <summary>Source label used for built-in entries.</summary>
    public const string Source = "built-in";

    private static readonly CapabilityCompatibilityRequirement ValidatedWindowsX64 = new(
        CapabilityPlatform.Windows,
        new Version(10, 0, 17763),
        CapabilityArchitecture.X64);

    /// <summary>Creates fresh built-in capability registrations.</summary>
    /// <returns>Built-in registrations, all enabled.</returns>
    public static IReadOnlyList<CapabilityRegistration> Create() =>
    [
        Register(new CapabilityDescriptor
        {
            Id = "system.info.read",
            Version = "1.0.0",
            DisplayName = "Read system information",
            Description = "Read basic operating system and architecture information without changing the system.",
            Category = "System",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "includeArchitecture",
                    CapabilityParameterType.Boolean,
                    Required: false,
                    Description: "Include the process architecture in the result.")
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("osVersion", CapabilityParameterType.String, "Operating system version."),
                new CapabilityOutputFieldDescriptor("platform", CapabilityParameterType.String, "Operating system platform."),
                new CapabilityOutputFieldDescriptor("architecture", CapabilityParameterType.String, "Process architecture when requested.")
            ],
            RequiredPermissions = ["system.info.read"],
            Risk = CapabilityRiskLevel.ReadOnly,
            RequiresConfirmation = false,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 10,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.system.info",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The result contains the operating system version and platform fields."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "application.launch",
            Version = "1.0.0",
            DisplayName = "Open application",
            Description = "Open an installed application selected by name.",
            Category = "Applications",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "application",
                    CapabilityParameterType.String,
                    Required: true,
                    Description: "Application name or identifier to open.",
                    MinimumLength: 1,
                    MaximumLength: 100)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("launched", CapabilityParameterType.Boolean, "Whether the application launch was accepted."),
                new CapabilityOutputFieldDescriptor("application", CapabilityParameterType.String, "Application identifier that was opened.")
            ],
            RequiredPermissions = ["application.launch"],
            Risk = CapabilityRiskLevel.LowImpactWrite,
            RequiresConfirmation = true,
            IsIdempotent = false,
            SupportsCancellation = true,
            TimeoutSeconds = 15,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.applications.launch",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The adapter reports whether the application process started."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "system.shutdown",
            Version = "1.0.0",
            DisplayName = "Shut down computer",
            Description = "Shut down or restart the computer after exact-plan confirmation.",
            Category = "System",
            Inputs = [],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("accepted", CapabilityParameterType.Boolean, "Whether the power request was accepted.")
            ],
            RequiredPermissions = ["system.power"],
            Risk = CapabilityRiskLevel.HighImpact,
            RequiresConfirmation = true,
            IsIdempotent = false,
            SupportsCancellation = false,
            TimeoutSeconds = 10,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.system.power",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The operating system accepts the shutdown request."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "file.search",
            Version = "1.0.0",
            DisplayName = "Search files",
            Description = "Search approved user locations for files matching a bounded query.",
            Category = "Files",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "file",
                    CapabilityParameterType.String,
                    Required: true,
                    Description: "File name or pattern to search for.",
                    MinimumLength: 1,
                    MaximumLength: 260)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("matchCount", CapabilityParameterType.Integer, "Number of matching files."),
                new CapabilityOutputFieldDescriptor("summary", CapabilityParameterType.String, "Bounded summary of matches.")
            ],
            RequiredPermissions = ["filesystem.read"],
            Risk = CapabilityRiskLevel.ReadOnly,
            RequiresConfirmation = false,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 20,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.files.search",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The result reports a match count and bounded summary."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "file.delete",
            Version = "1.0.0",
            DisplayName = "Delete file",
            Description = "Delete one file inside an approved user location after exact-plan confirmation.",
            Category = "Files",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "file",
                    CapabilityParameterType.String,
                    Required: true,
                    Description: "File to delete inside an approved location.",
                    MinimumLength: 1,
                    MaximumLength: 260)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("deleted", CapabilityParameterType.Boolean, "Whether the file was deleted."),
                new CapabilityOutputFieldDescriptor("file", CapabilityParameterType.String, "File that was deleted.")
            ],
            RequiredPermissions = ["filesystem.write"],
            Risk = CapabilityRiskLevel.HighImpact,
            RequiresConfirmation = true,
            IsIdempotent = false,
            SupportsCancellation = true,
            TimeoutSeconds = 15,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.files.delete",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The target file no longer exists after deletion."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "system.volume",
            Version = "1.0.0",
            DisplayName = "Set system volume",
            Description = "Change the default audio output volume to a bounded level.",
            Category = "System",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "level",
                    CapabilityParameterType.Integer,
                    Required: true,
                    Description: "Output volume level from 0 to 100.",
                    Minimum: 0,
                    Maximum: 100)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("level", CapabilityParameterType.Integer, "Requested output volume level.")
            ],
            RequiredPermissions = ["system.audio"],
            Risk = CapabilityRiskLevel.Moderate,
            RequiresConfirmation = true,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 10,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.system.audio",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The reported output volume matches the requested level."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "communication.email.send",
            Version = "1.0.0",
            DisplayName = "Send email",
            Description = "Compose and send an email to one bounded recipient address.",
            Category = "Communication",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "recipient",
                    CapabilityParameterType.String,
                    Required: true,
                    Description: "Email address of the recipient.",
                    MinimumLength: 3,
                    MaximumLength: 254)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("accepted", CapabilityParameterType.Boolean, "Whether the message was accepted."),
                new CapabilityOutputFieldDescriptor("recipient", CapabilityParameterType.String, "Recipient address.")
            ],
            RequiredPermissions = ["network.send"],
            Risk = CapabilityRiskLevel.Moderate,
            RequiresConfirmation = true,
            IsIdempotent = false,
            SupportsCancellation = true,
            TimeoutSeconds = 30,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "windows.communication.email",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The mail adapter confirms acceptance for the recipient."
        }),
        Register(new CapabilityDescriptor
        {
            Id = "host.probe.echo",
            Version = "1.0.0",
            DisplayName = "Run PowerShell host probe",
            Description = "Run an approved, side-effect-free PowerShell host probe that echoes bounded text to verify the automation path.",
            Category = "Diagnostics",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "text",
                    CapabilityParameterType.String,
                    Required: true,
                    Description: "Bounded text echoed by the approved PowerShell host probe.",
                    MinimumLength: 1,
                    MaximumLength: 512),
                new CapabilityParameterDescriptor(
                    "repeat",
                    CapabilityParameterType.Integer,
                    Required: false,
                    Description: "Number of times to count the echoed text, from 1 to 5.",
                    Minimum: 1,
                    Maximum: 5)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("schemaVersion", CapabilityParameterType.Integer, "Structured probe output schema version."),
                new CapabilityOutputFieldDescriptor("text", CapabilityParameterType.String, "Trimmed text echoed by the approved probe."),
                new CapabilityOutputFieldDescriptor("repeat", CapabilityParameterType.Integer, "Effective repeat count reported by the approved probe."),
                new CapabilityOutputFieldDescriptor("length", CapabilityParameterType.Integer, "Echoed text length multiplied by the repeat count.")
            ],
            RequiredPermissions = ["host.probe.invoke"],
            Risk = CapabilityRiskLevel.ReadOnly,
            RequiresConfirmation = false,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 15,
            ImplementationKind = CapabilityImplementationKind.PowerShell,
            ImplementationReference = "powershell.host.probe.echo",
            Dependencies = [],
            Compatibility = ValidatedWindowsX64,
            VerificationStrategy = "The approved PowerShell host probe reports schema version 1 and internally consistent text, repeat and length fields."
        })
    ];

    private static CapabilityRegistration Register(CapabilityDescriptor descriptor) =>
        new(descriptor, IsEnabled: true, Source);
}
