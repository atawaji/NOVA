using System.Reflection;
using NOVA.Contracts.Language;
using Xunit;

namespace NOVA.Language.Tests;

/// <summary>
/// Boundary tests that lock in the ownership split from the hybrid architecture:
/// contracts never depend on the engine, and the language layer has no access to
/// process, PowerShell or CLI execution.
/// </summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void Contracts_assembly_does_not_reference_the_engine()
    {
        var references = typeof(InterpretationEnvelope).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(references, a => a.Name is not null && a.Name.StartsWith("CIE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Language_adapter_does_not_reference_process_or_powershell_assemblies()
    {
        var references = typeof(CieLanguageService).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, name => name.StartsWith("System.Diagnostics.Process", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(references, name => name.StartsWith("System.Management", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(references, name => name.Equals("System.Management.Automation", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(references, name => name.StartsWith("CIE.Cli", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Learning_contracts_expose_no_execution_members()
    {
        var forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Execute", "ExecuteAsync", "Start", "StartAsync", "Launch",
            "Invoke", "InvokeAsync", "Run", "RunAsync", "Spawn", "Kill", "Shell"
        };

        var contractTypes = typeof(NOVA.Contracts.Learning.VocabularySnapshot).Assembly.GetTypes()
            .Where(t => t.Namespace == "NOVA.Contracts.Learning")
            .ToArray();

        Assert.NotEmpty(contractTypes);

        foreach (var type in contractTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(forbidden.Contains(method.Name), $"{type.Name}.{method.Name} looks like an execution entry point.");
            }
        }
    }

    [Fact]
    public void Language_contracts_expose_no_execution_members()
    {
        var forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Execute", "ExecuteAsync", "Start", "StartAsync", "Launch",
            "Invoke", "InvokeAsync", "Run", "RunAsync", "Spawn", "Kill", "Shell"
        };

        var contractTypes = typeof(InterpretationEnvelope).Assembly.GetTypes()
            .Where(t => t.Namespace == "NOVA.Contracts.Language")
            .ToArray();

        Assert.NotEmpty(contractTypes);

        foreach (var type in contractTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(forbidden.Contains(method.Name), $"{type.Name}.{method.Name} looks like an execution entry point.");
            }
        }
    }
}
