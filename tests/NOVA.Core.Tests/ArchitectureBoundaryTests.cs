using System.Reflection;
using NOVA.Contracts.Conversation;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class ArchitectureBoundaryTests
{
    private static readonly string[] ForbiddenTokens =
    [
        "System.Diagnostics.Process",
        "ProcessStartInfo",
        "Process.Start",
        "System.Management.Automation",
        "PowerShell.Create",
        "RunspaceFactory"
    ];

    private static readonly HashSet<string> ForbiddenExecutionMembers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Execute", "ExecuteAsync", "Start", "StartAsync", "Launch",
        "Invoke", "InvokeAsync", "Run", "RunAsync", "Spawn", "Kill", "Shell"
    };

    [Fact]
    public void CoreAndContractsDoNotReferenceProcessOrPowerShellApis()
    {
        var root = FindRepositoryRoot();
        var sourceFiles = new[]
            {
                Path.Combine(root, "src", "NOVA.Core"),
                Path.Combine(root, "src", "NOVA.Contracts")
            }
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(sourceFiles);
        foreach (var file in sourceFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var token in ForbiddenTokens)
            {
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void AppViewsDoNotInvokeProcessOrPowerShellApis()
    {
        var root = FindRepositoryRoot();
        var pageDirectory = Path.Combine(root, "src", "NOVA.App", "Pages");
        var sourceFiles = Directory.EnumerateFiles(pageDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(sourceFiles);
        foreach (var file in sourceFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var token in ForbiddenTokens)
            {
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void CoreProjectDoesNotReferenceLanguageOrEngineAssemblies()
    {
        var root = FindRepositoryRoot();
        var project = File.ReadAllText(Path.Combine(root, "src", "NOVA.Core", "NOVA.Core.csproj"));

        Assert.DoesNotContain("NOVA.Language", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CIE", project, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CoreProjectDoesNotReferencePowerShellOrProcessPackages()
    {
        var root = FindRepositoryRoot();
        var project = File.ReadAllText(Path.Combine(root, "src", "NOVA.Core", "NOVA.Core.csproj"));

        Assert.DoesNotContain("PowerShell", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System.Diagnostics.Process", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Microsoft.WindowsAppSDK", project, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Conversation_contracts_expose_no_execution_members()
    {
        var contractTypes = typeof(ConversationSnapshot).Assembly.GetTypes()
            .Where(type => type.Namespace == "NOVA.Contracts.Conversation")
            .ToArray();

        Assert.NotEmpty(contractTypes);
        foreach (var type in contractTypes)
        {
            foreach (var method in type.GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(
                    ForbiddenExecutionMembers.Contains(method.Name),
                    $"{type.Name}.{method.Name} looks like an execution entry point.");
            }
        }
    }

    [Fact]
    public void ConversationAndCapabilityServiceLayersDoNotReferenceExecutionNamespaces()
    {
        var root = FindRepositoryRoot();
        var directories = new[]
            {
                Path.Combine(root, "src", "NOVA.Core", "Conversation"),
                Path.Combine(root, "src", "NOVA.Core", "Capabilities"),
                Path.Combine(root, "src", "NOVA.Contracts", "Conversation"),
                Path.Combine(root, "src", "NOVA.Contracts", "Capabilities")
            };
        var sourceFiles = directories
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(sourceFiles);
        foreach (var file in sourceFiles)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("NOVA.Contracts.Execution", text, StringComparison.Ordinal);
            Assert.DoesNotContain("NOVA.Core.Execution", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Capability_contracts_expose_no_execution_members()
    {
        var contractTypes = typeof(NOVA.Contracts.Capabilities.CapabilityDescriptor).Assembly.GetTypes()
            .Where(type => type.Namespace == "NOVA.Contracts.Capabilities")
            .ToArray();

        Assert.NotEmpty(contractTypes);
        foreach (var type in contractTypes)
        {
            foreach (var method in type.GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(
                    ForbiddenExecutionMembers.Contains(method.Name),
                    $"{type.Name}.{method.Name} looks like an execution entry point.");
            }
        }
    }

    [Fact]
    public void Authorization_contracts_expose_no_execution_members()
    {
        var contractTypes = typeof(NOVA.Contracts.Authorization.AuthorizationAuditRecord).Assembly
            .GetTypes()
            .Where(type => type.Namespace == "NOVA.Contracts.Authorization")
            .ToArray();

        Assert.NotEmpty(contractTypes);
        foreach (var type in contractTypes)
        {
            foreach (var method in type.GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(
                    ForbiddenExecutionMembers.Contains(method.Name),
                    $"{type.Name}.{method.Name} looks like an execution entry point.");
            }
        }
    }

    [Fact]
    public void Permission_store_and_service_do_not_reference_execution_namespaces()
    {
        var root = FindRepositoryRoot();
        var files = new[]
        {
            Path.Combine(root, "src", "NOVA.Contracts", "Authorization", "PermissionContracts.cs"),
            Path.Combine(root, "src", "NOVA.Core", "Authorization", "PermissionService.cs"),
            Path.Combine(root, "src", "NOVA.Core", "Authorization", "SqlitePermissionStore.cs")
        };

        foreach (var file in files)
        {
            Assert.True(File.Exists(file), $"Missing authorization source file: {file}");
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("NOVA.Contracts.Execution", text, StringComparison.Ordinal);
            Assert.DoesNotContain("NOVA.Core.Execution", text, StringComparison.Ordinal);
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
