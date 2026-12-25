using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

/// <summary>
/// Resolves the packaged NOVA PowerShell host assets and provides the integrity-pinned
/// reviewed self-test module descriptor. The probe module performs no system side effects
/// and exists to verify the production host protocol and packaged asset integrity.
/// </summary>
public static class PowerShellHostAssets
{
    /// <summary>Identifier of the packaged harmless host probe module.</summary>
    public const string PackagedProbeModuleId = "nova.host.probe";

    /// <summary>Version of the packaged harmless host probe module.</summary>
    public const string PackagedProbeModuleVersion = "1.0.0";

    /// <summary>Pinned SHA-256 of the packaged worker host script.</summary>
    public const string PackagedWorkerScriptSha256 = "b82db94c2e1b3bafa1968d45b31823bd078a14d277f2fae795d8272d0a384de1";

    /// <summary>Pinned SHA-256 of the packaged probe module manifest.</summary>
    public const string PackagedProbeManifestSha256 = "9137cb5e1746861eb0dfa04e161cb2af1d50a5d9e3a448ab9824cef413bd0e18";

    /// <summary>Pinned SHA-256 of the packaged probe module script.</summary>
    public const string PackagedProbeScriptSha256 = "722ca4f96f1c190d6f5b2a76d5ea835aec4b139e4209ddeb266cca1ce1317779";

    /// <summary>Absolute path of the packaged worker script next to the host assembly.</summary>
    public static string DefaultWorkerScriptPath =>
        Path.Combine(AppContext.BaseDirectory, "worker", "NovaPowerShellWorker.ps1");

    /// <summary>
    /// Creates the approved module descriptor for the packaged host probe module.
    /// </summary>
    /// <param name="assetRoot">
    /// Optional root directory containing <c>modules\NovaHostProbe</c>; defaults to the
    /// application base directory for packaged assets.
    /// </param>
    /// <returns>Integrity-pinned descriptor for the harmless probe functions.</returns>
    public static ApprovedPowerShellModule GetPackagedProbeModule(string? assetRoot = null)
    {
        var root = string.IsNullOrWhiteSpace(assetRoot)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(assetRoot);
        var moduleDirectory = Path.Combine(root, "modules", "NovaHostProbe");

        return new ApprovedPowerShellModule(
            PackagedProbeModuleId,
            PackagedProbeModuleVersion,
            moduleDirectory,
            "NovaHostProbe.psd1",
            "NovaHostProbe.psm1",
            PackagedProbeManifestSha256,
            PackagedProbeScriptSha256,
            [
                new ApprovedPowerShellFunction(
                    "Get-NovaHostProbeEcho",
                    [
                        new ApprovedPowerShellParameter("Text", PowerShellValueKind.String, Required: true, MinimumStringLength: 1, MaximumStringLength: 512),
                        new ApprovedPowerShellParameter("Repeat", PowerShellValueKind.Integer, Required: false, MinimumIntegerValue: 1, MaximumIntegerValue: 5)
                    ],
                    [
                        new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("text", PowerShellValueKind.String, MaximumStringLength: 512),
                        new ApprovedPowerShellOutputField("repeat", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("length", PowerShellValueKind.Integer)
                    ]),
                new ApprovedPowerShellFunction(
                    "Test-NovaHostProbeDelay",
                    [
                        new ApprovedPowerShellParameter("DelayMilliseconds", PowerShellValueKind.Integer, Required: false, MinimumIntegerValue: 1, MaximumIntegerValue: 30000)
                    ],
                    [
                        new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("completed", PowerShellValueKind.Boolean),
                        new ApprovedPowerShellOutputField("delayMs", PowerShellValueKind.Integer)
                    ]),
                new ApprovedPowerShellFunction(
                    "Test-NovaHostProbeFailure",
                    [
                        new ApprovedPowerShellParameter("Message", PowerShellValueKind.String, Required: false, MinimumStringLength: 1, MaximumStringLength: 200)
                    ],
                    [
                        new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer)
                    ]),
                new ApprovedPowerShellFunction(
                    "Test-NovaHostProbeInvalidOutput",
                    [],
                    [
                        new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("text", PowerShellValueKind.String, MaximumStringLength: 512)
                    ]),
                new ApprovedPowerShellFunction(
                    "Write-NovaHostProbeStream",
                    [],
                    [
                        new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("completed", PowerShellValueKind.Boolean)
                    ]),
                new ApprovedPowerShellFunction(
                    "Test-NovaHostProbeEnvironment",
                    [
                        new ApprovedPowerShellParameter("VariableName", PowerShellValueKind.String, Required: true, MinimumStringLength: 1, MaximumStringLength: 64)
                    ],
                    [
                        new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("variablePresent", PowerShellValueKind.Boolean),
                        new ApprovedPowerShellOutputField("variableLength", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("modulePathEmpty", PowerShellValueKind.Boolean),
                        new ApprovedPowerShellOutputField("telemetryOptOut", PowerShellValueKind.Boolean),
                        new ApprovedPowerShellOutputField("unexpectedEnvironmentKeyCount", PowerShellValueKind.Integer),
                        new ApprovedPowerShellOutputField("workingDirectoryMatchesTemp", PowerShellValueKind.Boolean)
                    ])
            ]);
    }
}


