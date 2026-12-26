using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellProjectBoundaryTests
{
    [Fact]
    public void PowerShellProjectReferencesOnlyContractsAndPackagedAssets()
    {
        var project = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "src",
            "NOVA.PowerShell",
            "NOVA.PowerShell.csproj"));

        Assert.Contains("NOVA.Contracts.csproj", project, StringComparison.Ordinal);
        Assert.DoesNotContain("NOVA.Core", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOVA.App", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOVA.Windows", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOVA.Language", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CIE", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Microsoft.WindowsAppSDK", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System.Management.Automation", project, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProbeBridgeUsesOnlyTypedHostProtocolAndNoCoreOrRawScriptSurface()
    {
        var bridgePath = Path.Combine(
            FindRepositoryRoot(),
            "src",
            "NOVA.PowerShell",
            "PowerShellProbeEchoCapability.cs");
        Assert.True(File.Exists(bridgePath), $"Missing probe bridge source file: {bridgePath}");
        var text = File.ReadAllText(bridgePath);

        Assert.DoesNotContain("NOVA.Core", text, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Diagnostics.Process", text, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Management.Automation", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RunspaceFactory", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Expression", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AddScript", text, StringComparison.Ordinal);
        Assert.Contains("\"Get-NovaHostProbeEcho\"", text, StringComparison.Ordinal);
        Assert.Contains("IPowerShellHost", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProbeBridgeIsRegisteredInProductionComposition()
    {
        var appServicesPath = Path.Combine(
            FindRepositoryRoot(),
            "src",
            "NOVA.App",
            "Services",
            "AppServices.cs");
        var text = File.ReadAllText(appServicesPath);

        Assert.Contains("new PowerShellProbeEchoCapability(CreatePowerShellProbeHost)", text, StringComparison.Ordinal);
        Assert.Contains("PowerShellHostAssets.GetPackagedProbeModule()", text, StringComparison.Ordinal);
        Assert.Contains("PowerShellHostAssets.PackagedWorkerScriptSha256", text, StringComparison.Ordinal);
        Assert.Contains("PowerShellHostContract.TargetPowerShellVersion", text, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "NOVA.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root.");
    }
}
