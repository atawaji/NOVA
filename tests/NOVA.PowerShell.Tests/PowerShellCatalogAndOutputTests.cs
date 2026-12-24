using System.Text;
using System.Text.Json;
using NOVA.Contracts.Automation;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellCatalogAndOutputTests
{
    private const string SimpleScript = """
        Set-StrictMode -Version Latest
        function Get-NovaTestEcho {
            [CmdletBinding()]
            [OutputType([pscustomobject])]
            param([Parameter(Mandatory)][string]$Text)
            [pscustomobject]@{ schemaVersion = 1; text = $Text }
        }
        Export-ModuleMember -Function @('Get-NovaTestEcho')
        """;

    private static ApprovedPowerShellFunction EchoFunction => new(
        "Get-NovaTestEcho",
        [new ApprovedPowerShellParameter("Text", PowerShellValueKind.String, Required: true, MinimumStringLength: 1, MaximumStringLength: 128)],
        [new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer)]);

    [Fact]
    public void Packaged_assets_exist_and_match_pinned_hashes()
    {
        var workerPath = PowerShellHostAssets.DefaultWorkerScriptPath;
        Assert.True(File.Exists(workerPath), "The packaged worker script was not copied to the test output.");
        Assert.Equal(
            PowerShellHostAssets.PackagedWorkerScriptSha256,
            PowerShellModuleCatalog.ComputeSha256(workerPath));

        var probe = PowerShellHostAssets.GetPackagedProbeModule();
        var manifestPath = Path.Combine(probe.ModuleDirectory, probe.ManifestFileName);
        var scriptPath = Path.Combine(probe.ModuleDirectory, probe.ScriptFileName);
        Assert.True(File.Exists(manifestPath));
        Assert.True(File.Exists(scriptPath));
        Assert.Equal(probe.ManifestSha256, PowerShellModuleCatalog.ComputeSha256(manifestPath));
        Assert.Equal(probe.ScriptSha256, PowerShellModuleCatalog.ComputeSha256(scriptPath));
        Assert.Equal("1.0.0", probe.ModuleVersion);
        Assert.Equal(6, probe.Functions.Count);

        var registered = PowerShellModuleCatalog.Build([probe]);
        Assert.Single(registered);
        Assert.Equal(6, registered[probe.ModuleId].Functions.Count);
    }

    [Fact]
    public void Packaged_probe_assets_in_a_clean_directory_verify_and_reject_tampering()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nova-ps-packaged-" + Guid.NewGuid().ToString("N"));
        var moduleDirectory = Path.Combine(tempRoot, "modules", "NovaHostProbe");
        Directory.CreateDirectory(moduleDirectory);
        try
        {
            var source = PowerShellHostAssets.GetPackagedProbeModule();
            foreach (var fileName in new[] { source.ManifestFileName, source.ScriptFileName })
            {
                File.Copy(Path.Combine(source.ModuleDirectory, fileName), Path.Combine(moduleDirectory, fileName));
            }

            var copied = PowerShellHostAssets.GetPackagedProbeModule(tempRoot);
            var registered = PowerShellModuleCatalog.Build([copied]);
            Assert.True(PowerShellModuleCatalog.VerifyIntegrity(registered[copied.ModuleId], out _));

            File.AppendAllText(Path.Combine(moduleDirectory, copied.ScriptFileName), "\n", new UTF8Encoding(false));
            Assert.False(PowerShellModuleCatalog.VerifyIntegrity(registered[copied.ModuleId], out var errorCode));
            Assert.Equal("module_integrity_mismatch", errorCode);

            Assert.Throws<PowerShellHostConfigurationException>(() => PowerShellModuleCatalog.Build([copied]));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void Catalog_rejects_malformed_and_forbidden_module_descriptors()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nova-ps-catalog-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var valid = TemporaryTestModule.Create(tempRoot, "nova.test.valid", SimpleScript, [EchoFunction]);

            var descriptor = valid.Descriptor;

            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { ModuleId = "Nova.Test" }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { ModuleId = "no-dot" }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { ModuleVersion = "1.0" }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { ManifestSha256 = "abc" }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { ModuleDirectory = "relative/path" }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { ManifestFileName = "..\\evil.psd1" }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { Functions = [] }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor, descriptor]));

            var badFunctionId = EchoFunction with { FunctionId = "Get-Echo; Remove-Item" };
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { Functions = [badFunctionId] }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build([descriptor with { Functions = [EchoFunction, EchoFunction] }]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build(
                [
                    descriptor with
                    {
                        Functions =
                        [
                            EchoFunction with
                            {
                                Parameters =
                                [
                                    new ApprovedPowerShellParameter("Text", PowerShellValueKind.String, MinimumStringLength: 5, MaximumStringLength: 2)
                                ]
                            }
                        ]
                    }
                ]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build(
                [
                    descriptor with
                    {
                        Functions =
                        [
                            EchoFunction with
                            {
                                Parameters =
                                [
                                    new ApprovedPowerShellParameter("Text", PowerShellValueKind.Integer, MinimumIntegerValue: 5, MaximumIntegerValue: 2)
                                ]
                            }
                        ]
                    }
                ]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build(
                [
                    descriptor with
                    {
                        Functions =
                        [
                            EchoFunction with
                            {
                                Outputs =
                                [
                                    new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                                    new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.String)
                                ]
                            }
                        ]
                    }
                ]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build(
                [
                    descriptor with
                    {
                        Functions =
                        [
                            EchoFunction with
                            {
                                Outputs =
                                [
                                    new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.String, MaximumStringLength: PowerShellHostContract.MaxStringLength + 1)
                                ]
                            }
                        ]
                    }
                ]));
            Assert.Throws<PowerShellHostConfigurationException>(() =>
                PowerShellModuleCatalog.Build(
                [
                    descriptor with
                    {
                        Functions =
                        [
                            EchoFunction with
                            {
                                Parameters =
                                [
                                    new ApprovedPowerShellParameter("Text", PowerShellValueKind.String),
                                    new ApprovedPowerShellParameter("text", PowerShellValueKind.String)
                                ]
                            }
                        ]
                    }
                ]));
        }
        finally
        {
            DeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void Catalog_rejects_forbidden_script_manifest_extra_files_and_hash_mismatches()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nova-ps-policy-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var forbiddenScript = TemporaryTestModule.Create(
                tempRoot,
                "nova.test.forbidden",
                SimpleScript + "\nInvoke-Expression '1 + 1'\n",
                [EchoFunction]))
            {
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([forbiddenScript.Descriptor]));
            }

            using (var processScript = TemporaryTestModule.Create(
                tempRoot,
                "nova.test.process",
                SimpleScript + "\nStart-Process -FilePath 'cmd.exe'\n",
                [EchoFunction]))
            {
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([processScript.Descriptor]));
            }

            using (var forbiddenManifest = TemporaryTestModule.Create(
                tempRoot,
                "nova.test.manifest",
                SimpleScript,
                [EchoFunction],
                manifestContentOverride: """
                    @{
                        RootModule        = 'TestModule.psm1'
                        ModuleVersion     = '1.0.0'
                        GUID              = '2c4f1b33-9d7b-4a6e-8a9c-1f2e3d4c5b6a'
                        ScriptsToProcess  = @('evil.ps1')
                        FunctionsToExport = @('Get-NovaTestEcho')
                    }
                    """))
            {
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([forbiddenManifest.Descriptor]));
            }

            using (var wrongRoot = TemporaryTestModule.Create(
                tempRoot,
                "nova.test.root",
                SimpleScript,
                [EchoFunction],
                manifestContentOverride: """
                    @{
                        RootModule        = 'Other.psm1'
                        ModuleVersion     = '1.0.0'
                        GUID              = '2c4f1b33-9d7b-4a6e-8a9c-1f2e3d4c5b6a'
                        FunctionsToExport = @('Get-NovaTestEcho')
                    }
                    """))
            {
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([wrongRoot.Descriptor]));
            }

            using (var withExtra = TemporaryTestModule.Create(tempRoot, "nova.test.extra", SimpleScript, [EchoFunction]))
            {
                File.WriteAllText(Path.Combine(withExtra.DirectoryPath, "extra.txt"), "unexpected", new UTF8Encoding(false));
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([withExtra.Descriptor]));
            }

            using (var tampered = TemporaryTestModule.Create(tempRoot, "nova.test.tampered", SimpleScript, [EchoFunction]))
            {
                File.AppendAllText(
                    Path.Combine(tampered.DirectoryPath, tampered.Descriptor.ScriptFileName),
                    "\n",
                    new UTF8Encoding(false));
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([tampered.Descriptor]));
            }

            using (var missing = TemporaryTestModule.Create(tempRoot, "nova.test.missing", SimpleScript, [EchoFunction]))
            {
                File.Delete(Path.Combine(missing.DirectoryPath, missing.Descriptor.ScriptFileName));
                Assert.Throws<PowerShellHostConfigurationException>(() =>
                    PowerShellModuleCatalog.Build([missing.Descriptor]));
            }
        }
        finally
        {
            DeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void Output_validator_enforces_exact_schema_types_and_bounds()
    {
        var function = new ApprovedPowerShellFunction(
            "Get-NovaTestShape",
            [],
            [
                new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                new ApprovedPowerShellOutputField("text", PowerShellValueKind.String, MaximumStringLength: 5),
                new ApprovedPowerShellOutputField("flag", PowerShellValueKind.Boolean),
                new ApprovedPowerShellOutputField("note", PowerShellValueKind.String, Required: false, MaximumStringLength: 10)
            ]);

        AssertValid("""{"schemaVersion":1,"text":"abc","flag":true}""", function);
        AssertValid("""{"schemaVersion":1,"text":"abc","flag":false,"note":"ok"}""", function);
        AssertInvalid("""{"schemaVersion":1,"text":"abcdef","flag":true}""", function);
        AssertInvalid("""{"schemaVersion":"1","text":"abc","flag":true}""", function);
        AssertInvalid("""{"schemaVersion":1,"text":"abc","flag":"true"}""", function);
        AssertInvalid("""{"schemaVersion":1,"text":"abc"}""", function);
        AssertInvalid("""{"schemaVersion":1,"text":"abc","flag":true,"extra":1}""", function);
        AssertInvalid("""{"schemaVersion":1,"text":"abc","flag":true,"note":"12345678901"}""", function);
        AssertInvalid("""[1,2,3]""", function);
        AssertInvalid("""null""", function);
        AssertInvalid("""{"schemaVersion":1.5,"text":"abc","flag":true}""", function);
    }

    private static void AssertValid(string json, ApprovedPowerShellFunction function)
    {
        using var document = JsonDocument.Parse(json);
        Assert.True(PowerShellOutputValidator.Validate(document.RootElement, function, out _));
    }

    private static void AssertInvalid(string json, ApprovedPowerShellFunction function)
    {
        using var document = JsonDocument.Parse(json);
        Assert.False(PowerShellOutputValidator.Validate(document.RootElement, function, out var errorCode));
        Assert.Equal("output_invalid", errorCode);
    }

    private static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }
}
