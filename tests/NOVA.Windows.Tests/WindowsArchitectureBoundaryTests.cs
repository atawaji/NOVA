using System.Reflection;
using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsArchitectureBoundaryTests
{
    private static readonly string[] ForbiddenAdapterNamespaces =
    [
        "NOVA.Core",
        "NOVA.App",
        "NOVA.Language",
        "NOVA.PowerShell",
        "NOVA.Contracts.Authorization",
        "NOVA.Contracts.Automation"
    ];

    private static readonly string[] ForbiddenRequestPropertyTokens =
    [
        "Command",
        "CommandLine",
        "Arguments",
        "Script",
        "Verb",
        "Shell"
    ];

    [Fact]
    public void WindowsProjectReferencesOnlyContracts()
    {
        var project = File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), "src", "NOVA.Windows", "NOVA.Windows.csproj"));

        Assert.Contains("NOVA.Contracts.csproj", project, StringComparison.Ordinal);
        Assert.DoesNotContain("NOVA.Core", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOVA.App", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOVA.Language", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOVA.PowerShell", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CIE", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System.Management.Automation", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System.Diagnostics.Process", project, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WindowsAdapterLayerDoesNotReferenceCoreViewsLanguageOrPowerShell()
    {
        var directory = Path.Combine(FindRepositoryRoot(), "src", "NOVA.Windows");
        var sourceFiles = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(sourceFiles);
        foreach (var file in sourceFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var forbidden in ForbiddenAdapterNamespaces)
            {
                Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
            }

            Assert.DoesNotContain("System.Management.Automation", text, StringComparison.Ordinal);
            Assert.DoesNotContain("RunspaceFactory", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WindowsContractRequestsExposeNoRawCommandLineSurface()
    {
        var contractTypes = typeof(WindowsIntegrationContract).Assembly.GetTypes()
            .Where(type => type.Namespace == "NOVA.Contracts.Windows")
            .ToArray();

        Assert.NotEmpty(contractTypes);
        foreach (var type in contractTypes)
        {
            foreach (var property in type.GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                foreach (var token in ForbiddenRequestPropertyTokens)
                {
                    Assert.False(
                        property.Name.Contains(token, StringComparison.OrdinalIgnoreCase),
                        $"{type.Name}.{property.Name} exposes a raw command-line style property.");
                }
            }
        }
    }

    [Fact]
    public void AppPagesDoNotReferenceWindowsAdaptersDirectly()
    {
        var pageDirectory = Path.Combine(FindRepositoryRoot(), "src", "NOVA.App", "Pages");
        var sourceFiles = Directory.EnumerateFiles(pageDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(sourceFiles);
        foreach (var file in sourceFiles)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("using NOVA.Windows", text, StringComparison.Ordinal);
            Assert.DoesNotContain("NOVA.Windows.", text, StringComparison.Ordinal);
        }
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
