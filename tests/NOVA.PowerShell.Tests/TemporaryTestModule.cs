using NOVA.Contracts.Automation;

namespace NOVA.PowerShell.Tests;

internal sealed class TemporaryTestModule : IDisposable
{
    private TemporaryTestModule(
        string directoryPath,
        ApprovedPowerShellModule descriptor)
    {
        DirectoryPath = directoryPath;
        Descriptor = descriptor;
    }

    public string DirectoryPath { get; }
    public ApprovedPowerShellModule Descriptor { get; }

    public static TemporaryTestModule Create(
        string rootDirectory,
        string moduleId,
        string scriptContent,
        IReadOnlyList<ApprovedPowerShellFunction> functions,
        string moduleVersion = "1.0.0",
        string? manifestContentOverride = null)
    {
        var directoryPath = Path.Combine(
            rootDirectory,
            "modules",
            moduleId + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directoryPath);

        const string manifestFileName = "TestModule.psd1";
        const string scriptFileName = "TestModule.psm1";
        var scriptPath = Path.Combine(directoryPath, scriptFileName);
        var manifestPath = Path.Combine(directoryPath, manifestFileName);
        File.WriteAllText(scriptPath, scriptContent, new System.Text.UTF8Encoding(false));

        var exports = string.Join(
            ", ",
            functions.Select(function => $"'{function.FunctionId}'"));
        var manifest = manifestContentOverride ?? $$"""
            @{
                RootModule        = 'TestModule.psm1'
                ModuleVersion     = '{{moduleVersion}}'
                GUID              = '2c4f1b33-9d7b-4a6e-8a9c-1f2e3d4c5b6a'
                Author            = 'NOVA'
                CompanyName       = 'NOVA'
                Copyright         = 'NOVA'
                Description       = 'Temporary host integration test module.'
                PowerShellVersion = '7.4'
                FunctionsToExport = @({{exports}})
                CmdletsToExport   = @()
                VariablesToExport = @()
                AliasesToExport   = @()
            }
            """;
        File.WriteAllText(manifestPath, manifest, new System.Text.UTF8Encoding(false));

        var descriptor = new ApprovedPowerShellModule(
            moduleId,
            moduleVersion,
            directoryPath,
            manifestFileName,
            scriptFileName,
            PowerShellModuleCatalog.ComputeSha256(manifestPath),
            PowerShellModuleCatalog.ComputeSha256(scriptPath),
            functions);

        return new TemporaryTestModule(directoryPath, descriptor);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(DirectoryPath))
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Test cleanup is best-effort.
        }
    }
}
