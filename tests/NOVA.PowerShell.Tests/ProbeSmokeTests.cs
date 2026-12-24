using NOVA.Contracts.Automation;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellHostSmokeTests
{
    [Fact]
    public async Task Host_invokes_approved_probe_echo_and_validates_output()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost();

        var result = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(
                ("Text", PowerShellParameterValue.FromString("  NOVA host  ")),
                ("Repeat", PowerShellParameterValue.FromInteger(2)))));

        Assert.Equal(PowerShellInvocationStatus.Succeeded, result.Status);
        Assert.Null(result.ErrorCode);
        Assert.NotNull(result.Data);
        Assert.Equal(1, result.Data.Value.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("NOVA host", result.Data.Value.GetProperty("text").GetString());
        Assert.Equal(2, result.Data.Value.GetProperty("repeat").GetInt32());
        Assert.Equal(18, result.Data.Value.GetProperty("length").GetInt32());
        Assert.False(result.OutcomeUncertain);
        Assert.True(result.IsRetrySafe);
    }
}
