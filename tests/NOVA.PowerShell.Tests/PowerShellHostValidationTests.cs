using NOVA.Contracts.Automation;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellHostValidationTests
{
    [Fact]
    public async Task Constructor_validates_bounded_options_and_assets()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        var validOptions = environment.CreateOptions();

        Assert.Throws<ArgumentNullException>(() => new PowerShellHost(null!, [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, maxWorkers: 0), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, maxWorkers: PowerShellHostContract.MaxWorkers + 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, queueCapacity: 0), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, queueCapacity: PowerShellHostContract.MaxQueueCapacity + 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, defaultTimeoutMilliseconds: PowerShellHostContract.MinTimeoutMilliseconds - 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, defaultTimeoutMilliseconds: PowerShellHostContract.MaxTimeoutMilliseconds + 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, startupTimeoutMilliseconds: PowerShellHostContract.MinWorkerStartupTimeoutMilliseconds - 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, startupTimeoutMilliseconds: PowerShellHostContract.MaxWorkerStartupTimeoutMilliseconds + 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, circuitFailureThreshold: 0), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, circuitFailureThreshold: PowerShellHostContract.MaxCircuitFailureThreshold + 1), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, circuitCooldownSeconds: 0), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, circuitCooldownSeconds: PowerShellHostContract.MaxCircuitCooldownSeconds + 1), [environment.ProbeModule]));

        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, requiredPowerShellVersion: "7.6"), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, powerShellExecutablePath: "pwsh.exe"), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, powerShellExecutablePath: Path.Combine(environment.ScratchDirectory, "missing-pwsh.exe")), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, workerScriptPath: "worker.ps1"), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, workerScriptPath: Path.Combine(environment.ScratchDirectory, "missing-worker.ps1")), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, workerScriptSha256: new string('0', 64)), [environment.ProbeModule]));
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, workerScriptSha256: "not-a-hash"), [environment.ProbeModule]));

        var scratchFile = Path.Combine(environment.ScratchDirectory, "scratch-file.txt");
        await File.WriteAllTextAsync(scratchFile, "x");
        Assert.Throws<PowerShellHostConfigurationException>(() =>
            new PowerShellHost(With(validOptions, scratchDirectoryPath: scratchFile), [environment.ProbeModule]));

        var tempRoot = Path.Combine(Path.GetTempPath(), "nova-ps-validation-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var module = TemporaryTestModule.Create(tempRoot, "nova.test.valid", "Set-StrictMode -Version Latest", []);
            Assert.Throws<PowerShellHostConfigurationException>(() => new PowerShellHost(validOptions, [module.Descriptor]));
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
    public async Task Host_accepts_explicit_pinned_worker_hash_and_empty_initial_state()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = new PowerShellHost(
            environment.CreateOptions(
                workerScriptSha256: PowerShellHostAssets.PackagedWorkerScriptSha256),
            [environment.ProbeModule]);

        var health = host.GetHealth();
        Assert.Equal(PowerShellHostCircuitState.Closed, health.CircuitState);
        Assert.Equal(1, health.MaxWorkers);
        Assert.Equal(0, health.RunningWorkers);
        Assert.Equal(0, health.BusyWorkers);
        Assert.Equal(0, health.QueuedRequests);
        Assert.Equal(0, health.TotalInvocations);
        Assert.Equal(0, health.TotalWorkerStarts);
        Assert.Equal(0, health.WorkerRecycleCount);
        Assert.Null(health.CircuitOpenUntilUtc);
    }

    [Fact]
    public async Task Invalid_requests_are_rejected_before_any_worker_starts()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost(maxWorkers: 1, queueCapacity: 4);
        var parameters = PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("hello")));
        var rejected = new List<PowerShellInvocationResult>();

        rejected.Add(await host.InvokeAsync(null!));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", parameters) with { ModuleId = "nova.not.approved" }));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Invoke-Expression 'Get-Process'")));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho; Remove-Item -Recurse -Force .")));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho\nRemove-Item")));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho")));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", PowerShellTestEnvironment.Parameters(
            ("Text", PowerShellParameterValue.FromString("hello")),
            ("Command", PowerShellParameterValue.FromString("Remove-Item -Recurse ."))))));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", PowerShellTestEnvironment.Parameters(
            ("Text", PowerShellParameterValue.FromInteger(1))))));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", PowerShellTestEnvironment.Parameters(
            ("Text", PowerShellParameterValue.FromString("hello")),
            ("Repeat", PowerShellParameterValue.FromInteger(9))))));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", PowerShellTestEnvironment.Parameters(
            ("Text", PowerShellParameterValue.FromString(new string('a', 513)))))));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", PowerShellTestEnvironment.Parameters(
            ("Text", PowerShellParameterValue.FromString("hello\0world"))))));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", parameters, correlationId: "bad correlation id")));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", parameters, timeoutMilliseconds: 99)));
        rejected.Add(await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Get-NovaHostProbeEcho", parameters, timeoutMilliseconds: PowerShellHostContract.MaxTimeoutMilliseconds + 1)));
        rejected.Add(await host.InvokeAsync(new PowerShellInvocationRequest(
            PowerShellHostAssets.PackagedProbeModuleId,
            "Get-NovaHostProbeEcho",
            null!)));

        var expectedCodes = new[]
        {
            "request_invalid",
            "module_not_allowed",
            "function_not_allowed",
            "function_not_allowed",
            "function_not_allowed",
            "parameter_missing",
            "parameter_not_allowed",
            "parameter_invalid_type",
            "parameter_invalid_range",
            "parameter_invalid_length",
            "parameter_invalid_value",
            "correlation_id_invalid",
            "timeout_invalid",
            "timeout_invalid",
            "parameters_required"
        };

        Assert.Equal(expectedCodes.Length, rejected.Count);
        for (var index = 0; index < rejected.Count; index++)
        {
            var result = rejected[index];
            Assert.Equal(PowerShellInvocationStatus.Rejected, result.Status);
            Assert.Equal(expectedCodes[index], result.ErrorCode);
            Assert.False(result.OutcomeUncertain);
            Assert.True(result.IsRetrySafe);
            Assert.Null(result.Data);
            Assert.Empty(result.Warnings);
            Assert.NotEmpty(result.CorrelationId);
            Assert.True(PowerShellProtocol.IsSafeCorrelationId(result.CorrelationId));
            Assert.DoesNotContain("Remove-Item", result.SafeMessage, StringComparison.OrdinalIgnoreCase);
        }

        Assert.NotEqual("bad correlation id", rejected[11].CorrelationId);
        Assert.DoesNotContain("Remove-Item", rejected[3].SafeMessage, StringComparison.OrdinalIgnoreCase);

        var health = host.GetHealth();
        Assert.Equal(rejected.Count, health.TotalInvocations);
        Assert.Equal(rejected.Count, health.RejectedInvocations);
        Assert.Equal(0, health.SucceededInvocations);
        Assert.Equal(0, health.FailedInvocations);
        Assert.Equal(0, health.TotalWorkerStarts);
        Assert.Equal(0, health.RunningWorkers);
    }

    [Fact]
    public async Task Disposed_host_rejects_new_invocations_and_disposes_safely_twice()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        var host = environment.CreateProbeHost();
        var warm = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("warm")))));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, warm.Status);
        Assert.Equal(1, host.GetHealth().RunningWorkers);

        await host.DisposeAsync();
        await host.DisposeAsync();
        Assert.Equal(0, host.GetHealth().RunningWorkers);

        var result = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("after")))));
        Assert.Equal(PowerShellInvocationStatus.Rejected, result.Status);
        Assert.Equal("host_disposed", result.ErrorCode);
        Assert.False(result.OutcomeUncertain);
        Assert.True(result.IsRetrySafe);
        Assert.Equal(1, host.GetHealth().TotalWorkerStarts);
    }

    private static PowerShellHostOptions With(
        PowerShellHostOptions options,
        int? maxWorkers = null,
        int? queueCapacity = null,
        int? defaultTimeoutMilliseconds = null,
        int? startupTimeoutMilliseconds = null,
        int? circuitFailureThreshold = null,
        int? circuitCooldownSeconds = null,
        string? requiredPowerShellVersion = null,
        string? powerShellExecutablePath = null,
        string? workerScriptPath = null,
        string? workerScriptSha256 = null,
        string? scratchDirectoryPath = null) =>
        new()
        {
            PowerShellExecutablePath = powerShellExecutablePath ?? options.PowerShellExecutablePath,
            WorkerScriptPath = workerScriptPath ?? options.WorkerScriptPath,
            WorkerScriptSha256 = workerScriptSha256 ?? options.WorkerScriptSha256,
            ScratchDirectoryPath = scratchDirectoryPath ?? options.ScratchDirectoryPath,
            RequiredPowerShellVersion = requiredPowerShellVersion ?? options.RequiredPowerShellVersion,
            MaxWorkers = maxWorkers ?? options.MaxWorkers,
            QueueCapacity = queueCapacity ?? options.QueueCapacity,
            DefaultTimeoutMilliseconds = defaultTimeoutMilliseconds ?? options.DefaultTimeoutMilliseconds,
            WorkerStartupTimeoutMilliseconds = startupTimeoutMilliseconds ?? options.WorkerStartupTimeoutMilliseconds,
            CircuitFailureThreshold = circuitFailureThreshold ?? options.CircuitFailureThreshold,
            CircuitCooldownSeconds = circuitCooldownSeconds ?? options.CircuitCooldownSeconds
        };
}
