using System.Text;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Automation;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellHostIntegrationTests
{
    private static readonly string[] ProbeFunctions =
    [
        "Get-NovaHostProbeEcho",
        "Test-NovaHostProbeDelay",
        "Test-NovaHostProbeFailure",
        "Test-NovaHostProbeInvalidOutput",
        "Write-NovaHostProbeStream",
        "Test-NovaHostProbeEnvironment"
    ];

    [Fact]
    public async Task Approved_probe_functions_execute_with_typed_binding_and_literal_strings()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost();

        const string rawText = "  $(Remove-Item -Recurse C:\\nonexistent); 'quoted' \"x\"  ";
        var expectedText = rawText.Trim();
        var result = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(
                ("Text", PowerShellParameterValue.FromString(rawText)),
                ("Repeat", PowerShellParameterValue.FromInteger(2))),
            correlationId: "corr-echo.1:_-"));

        Assert.Equal(PowerShellInvocationStatus.Succeeded, result.Status);
        Assert.Equal("corr-echo.1:_-", result.CorrelationId);
        Assert.Equal(PowerShellHostContract.CurrentSchemaVersion, result.SchemaVersion);
        Assert.Equal(PowerShellHostAssets.PackagedProbeModuleId, result.ModuleId);
        Assert.Equal(PowerShellHostAssets.PackagedProbeModuleVersion, result.ModuleVersion);
        Assert.Equal("Get-NovaHostProbeEcho", result.FunctionId);
        Assert.Null(result.ErrorCode);
        Assert.NotNull(result.Data);
        Assert.Equal(1, result.Data.Value.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(expectedText, result.Data.Value.GetProperty("text").GetString());
        Assert.Equal(2, result.Data.Value.GetProperty("repeat").GetInt32());
        Assert.Equal(expectedText.Length * 2, result.Data.Value.GetProperty("length").GetInt32());
        Assert.Empty(result.Warnings);
        Assert.False(result.OutcomeUncertain);
        Assert.True(result.IsRetrySafe);
        Assert.True(result.DurationMs >= 0);

        var health = host.GetHealth();
        Assert.Equal(1, health.TotalInvocations);
        Assert.Equal(1, health.SucceededInvocations);
        Assert.Equal(1, health.TotalWorkerStarts);
        Assert.Equal(1, health.RunningWorkers);
        Assert.Equal(0, health.BusyWorkers);
    }

    [Fact]
    public async Task Function_failure_and_warnings_are_redacted_and_not_retry_safe()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost();

        const string secret = "SECRET-VALUE-do-not-leak-42";
        var failure = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Test-NovaHostProbeFailure",
            PowerShellTestEnvironment.Parameters(("Message", PowerShellParameterValue.FromString(secret)))));
        Assert.Equal(PowerShellInvocationStatus.Failed, failure.Status);
        Assert.Equal("function_failed", failure.ErrorCode);
        Assert.Null(failure.Data);
        Assert.False(failure.OutcomeUncertain);
        Assert.False(failure.IsRetrySafe);
        Assert.DoesNotContain(secret, failure.SafeMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal);

        var streams = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Write-NovaHostProbeStream"));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, streams.Status);
        Assert.NotNull(streams.Data);
        Assert.True(streams.Data.Value.GetProperty("completed").GetBoolean());
        Assert.Equal(["function_warning_redacted"], streams.Warnings);
        Assert.DoesNotContain("probe-warning-secret-value", streams.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("probe-verbose-secret-value", streams.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("probe-information-secret-value", streams.ToString(), StringComparison.Ordinal);
        Assert.True(streams.IsRetrySafe);

        var health = host.GetHealth();
        Assert.Equal(2, health.TotalInvocations);
        Assert.Equal(1, health.SucceededInvocations);
        Assert.Equal(1, health.FailedInvocations);
        Assert.Equal(1, health.TotalWorkerStarts);
        Assert.Equal(0, health.WorkerRecycleCount);
    }

    [Fact]
    public async Task Invalid_structured_output_is_rejected_host_side_and_worker_recovers()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost();

        var invalid = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Test-NovaHostProbeInvalidOutput"));
        Assert.Equal(PowerShellInvocationStatus.Failed, invalid.Status);
        Assert.Equal("output_invalid", invalid.ErrorCode);
        Assert.Null(invalid.Data);
        Assert.False(invalid.OutcomeUncertain);
        Assert.False(invalid.IsRetrySafe);
        Assert.DoesNotContain("invalid output fixture", invalid.SafeMessage, StringComparison.Ordinal);
        Assert.Equal(1, host.GetHealth().WorkerRecycleCount);

        var recovery = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("recovered")))));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, recovery.Status);
        Assert.Equal(2, host.GetHealth().TotalWorkerStarts);
        Assert.Equal(1, host.GetHealth().RunningWorkers);
    }

    [Fact]
    public async Task Worker_environment_and_working_directory_are_constrained()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        const string variableName = "NOVA_TEST_PARENT_SECRET_ENV";
        var prior = Environment.GetEnvironmentVariable(variableName);
        Environment.SetEnvironmentVariable(variableName, "parent-secret-value");
        try
        {
            await using var host = environment.CreateProbeHost();
            var result = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
                "Test-NovaHostProbeEnvironment",
                PowerShellTestEnvironment.Parameters(("VariableName", PowerShellParameterValue.FromString(variableName)))));

            Assert.Equal(PowerShellInvocationStatus.Succeeded, result.Status);
            Assert.NotNull(result.Data);
            var data = result.Data.Value;
            Assert.False(data.GetProperty("variablePresent").GetBoolean());
            Assert.Equal(0, data.GetProperty("variableLength").GetInt32());
            Assert.True(data.GetProperty("modulePathEmpty").GetBoolean());
            Assert.True(data.GetProperty("telemetryOptOut").GetBoolean());
            Assert.Equal(0, data.GetProperty("unexpectedEnvironmentKeyCount").GetInt32());
            Assert.True(data.GetProperty("workingDirectoryMatchesTemp").GetBoolean());
            Assert.DoesNotContain("parent-secret-value", result.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableName, prior);
        }
    }

    [Fact]
    public async Task Timeout_recycles_worker_marks_outcome_uncertain_and_recovers()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost(defaultTimeoutMilliseconds: 200);

        var warm = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("warm"))),
            timeoutMilliseconds: 5000));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, warm.Status);

        var started = DateTimeOffset.UtcNow;
        var timedOut = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Test-NovaHostProbeDelay",
            PowerShellTestEnvironment.Parameters(("DelayMilliseconds", PowerShellParameterValue.FromInteger(5000)))));
        var elapsed = DateTimeOffset.UtcNow - started;

        Assert.Equal(PowerShellInvocationStatus.TimedOut, timedOut.Status);
        Assert.Equal("invocation_timeout", timedOut.ErrorCode);
        Assert.Null(timedOut.Data);
        Assert.True(timedOut.OutcomeUncertain);
        Assert.False(timedOut.IsRetrySafe);
        Assert.True(elapsed < TimeSpan.FromSeconds(6));
        Assert.Equal(1, host.GetHealth().WorkerRecycleCount);
        Assert.Equal(0, host.GetHealth().RunningWorkers);
        Assert.Equal(0, host.GetHealth().BusyWorkers);

        var recovery = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("after-timeout"))),
            timeoutMilliseconds: 5000));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, recovery.Status);
        Assert.Equal(2, host.GetHealth().TotalWorkerStarts);
        Assert.Equal(1, host.GetHealth().RunningWorkers);
        Assert.Equal(0, host.GetHealth().BusyWorkers);
    }

    [Fact]
    public async Task Cancellation_recycles_worker_and_reports_uncertain_outcome()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost(defaultTimeoutMilliseconds: 10000);
        var warm = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("warm")))));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, warm.Status);

        using var cancellation = new CancellationTokenSource();
        var task = host.InvokeAsync(
            PowerShellTestEnvironment.ProbeRequest(
                "Test-NovaHostProbeDelay",
                PowerShellTestEnvironment.Parameters(("DelayMilliseconds", PowerShellParameterValue.FromInteger(5000)))),
            cancellation.Token);
        await PowerShellTestEnvironment.WaitUntilAsync(() => host.GetHealth().BusyWorkers == 1, 3000);
        cancellation.Cancel();

        var result = await task;
        Assert.Equal(PowerShellInvocationStatus.Cancelled, result.Status);
        Assert.Equal("invocation_cancelled", result.ErrorCode);
        Assert.Null(result.Data);
        Assert.True(result.OutcomeUncertain);
        Assert.False(result.IsRetrySafe);
        Assert.Equal(1, host.GetHealth().WorkerRecycleCount);
        Assert.Equal(0, host.GetHealth().RunningWorkers);

        var recovery = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("after-cancel")))));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, recovery.Status);
        Assert.Equal(2, host.GetHealth().TotalWorkerStarts);
        Assert.Equal(1, host.GetHealth().RunningWorkers);
    }

    [Fact]
    public async Task Worker_crash_is_reported_recycled_and_recovered()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        var crashScript = """
            Set-StrictMode -Version Latest
            function Stop-NovaTestWorker {
                [CmdletBinding()]
                [OutputType([pscustomobject])]
                param()
                [System.Environment]::Exit(7)
            }
            function Get-NovaTestEcho {
                [CmdletBinding()]
                [OutputType([pscustomobject])]
                param([Parameter(Mandatory)][string]$Text)
                [pscustomobject]@{ schemaVersion = 1; text = $Text }
            }
            Export-ModuleMember -Function @('Stop-NovaTestWorker', 'Get-NovaTestEcho')
            """;
        using var module = TemporaryTestModule.Create(environment.ScratchDirectory, "nova.test.crash", crashScript, [
            new ApprovedPowerShellFunction(
                "Stop-NovaTestWorker",
                [],
                [new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer)]),
            new ApprovedPowerShellFunction(
                "Get-NovaTestEcho",
                [new ApprovedPowerShellParameter("Text", PowerShellValueKind.String, Required: true, MinimumStringLength: 1, MaximumStringLength: 128)],
                [
                    new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer),
                    new ApprovedPowerShellOutputField("text", PowerShellValueKind.String, MaximumStringLength: 128)
                ])
        ]);
        await using var host = new PowerShellHost(
            environment.CreateOptions(),
            [module.Descriptor]);

        var crashed = await host.InvokeAsync(new PowerShellInvocationRequest("nova.test.crash", "Stop-NovaTestWorker", new Dictionary<string, PowerShellParameterValue>()));
        Assert.Equal(PowerShellInvocationStatus.Failed, crashed.Status);
        Assert.Equal("worker_crashed", crashed.ErrorCode);
        Assert.Null(crashed.Data);
        Assert.True(crashed.OutcomeUncertain);
        Assert.False(crashed.IsRetrySafe);
        Assert.Equal(1, host.GetHealth().WorkerRecycleCount);
        Assert.Equal(0, host.GetHealth().RunningWorkers);

        var recovery = await host.InvokeAsync(new PowerShellInvocationRequest(
            "nova.test.crash",
            "Get-NovaTestEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("alive")))));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, recovery.Status);
        Assert.Equal("alive", recovery.Data!.Value.GetProperty("text").GetString());
        Assert.Equal(2, host.GetHealth().TotalWorkerStarts);
        Assert.Equal(1, host.GetHealth().RunningWorkers);
    }

    [Fact]
    public async Task Bounded_worker_pool_limits_concurrency_and_reports_peak()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost(maxWorkers: 2, queueCapacity: 16, defaultTimeoutMilliseconds: 10000);

        var tasks = Enumerable.Range(0, 4)
            .Select(_ => host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
                "Test-NovaHostProbeDelay",
                PowerShellTestEnvironment.Parameters(("DelayMilliseconds", PowerShellParameterValue.FromInteger(750))))))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.Equal(PowerShellInvocationStatus.Succeeded, result.Status));
        var health = host.GetHealth();
        Assert.Equal(4, health.TotalInvocations);
        Assert.Equal(4, health.SucceededInvocations);
        Assert.Equal(2, health.PeakConcurrentInvocations);
        Assert.InRange(health.TotalWorkerStarts, 1, 2);
        Assert.InRange(health.RunningWorkers, 1, 2);
        Assert.Equal(0, health.BusyWorkers);
        Assert.Equal(0, health.QueuedRequests);
    }

    [Fact]
    public async Task Queue_saturation_rejects_excess_requests_safely()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost(maxWorkers: 1, queueCapacity: 1, defaultTimeoutMilliseconds: 10000);

        var firstTask = host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Test-NovaHostProbeDelay",
            PowerShellTestEnvironment.Parameters(("DelayMilliseconds", PowerShellParameterValue.FromInteger(3500)))));
        await PowerShellTestEnvironment.WaitUntilAsync(() => host.GetHealth().BusyWorkers == 1, 10000);

        var secondTask = host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Test-NovaHostProbeDelay",
            PowerShellTestEnvironment.Parameters(("DelayMilliseconds", PowerShellParameterValue.FromInteger(100)))));
        await PowerShellTestEnvironment.WaitUntilAsync(() => host.GetHealth().QueuedRequests == 1, 5000);

        var excess = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("excess")))));
        Assert.Equal(PowerShellInvocationStatus.Rejected, excess.Status);
        Assert.Equal("queue_full", excess.ErrorCode);
        Assert.False(excess.OutcomeUncertain);
        Assert.True(excess.IsRetrySafe);
        Assert.Equal(1, host.GetHealth().QueuedRequests);

        var first = await firstTask;
        var second = await secondTask;
        Assert.Equal(PowerShellInvocationStatus.Succeeded, first.Status);
        Assert.Equal(PowerShellInvocationStatus.Succeeded, second.Status);
        Assert.Equal(0, host.GetHealth().QueuedRequests);
        Assert.Equal(0, host.GetHealth().BusyWorkers);
        Assert.Equal(3, host.GetHealth().TotalInvocations);
        Assert.Equal(1, host.GetHealth().RejectedInvocations);
    }

    [Fact]
    public async Task Circuit_breaker_opens_rejects_and_recovers_half_open()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost(
            maxWorkers: 1,
            defaultTimeoutMilliseconds: 150,
            circuitFailureThreshold: 2,
            circuitCooldownSeconds: 1);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var failed = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
                "Test-NovaHostProbeDelay",
                PowerShellTestEnvironment.Parameters(("DelayMilliseconds", PowerShellParameterValue.FromInteger(5000)))));
            Assert.Equal(PowerShellInvocationStatus.TimedOut, failed.Status);
            Assert.Equal("invocation_timeout", failed.ErrorCode);
        }

        var openHealth = host.GetHealth();
        Assert.Equal(PowerShellHostCircuitState.Open, openHealth.CircuitState);
        Assert.NotNull(openHealth.CircuitOpenUntilUtc);
        Assert.Equal(2, openHealth.ConsecutiveInfrastructureFailures);
        Assert.Equal(2, openHealth.TotalWorkerStarts);

        var rejected = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("blocked")))));
        Assert.Equal(PowerShellInvocationStatus.Rejected, rejected.Status);
        Assert.Equal("circuit_open", rejected.ErrorCode);
        Assert.True(rejected.IsRetrySafe);
        Assert.False(rejected.OutcomeUncertain);
        Assert.Equal(2, host.GetHealth().TotalWorkerStarts);

        await Task.Delay(1100);
        Assert.Equal(PowerShellHostCircuitState.HalfOpen, host.GetHealth().CircuitState);

        var probe = await host.InvokeAsync(
            PowerShellTestEnvironment.ProbeRequest(
                "Get-NovaHostProbeEcho",
                PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("probe"))),
                timeoutMilliseconds: 5000));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, probe.Status);

        var closedHealth = host.GetHealth();
        Assert.Equal(PowerShellHostCircuitState.Closed, closedHealth.CircuitState);
        Assert.Equal(0, closedHealth.ConsecutiveInfrastructureFailures);
        Assert.Null(closedHealth.CircuitOpenUntilUtc);
        Assert.Equal(3, closedHealth.TotalWorkerStarts);
    }

    [Fact]
    public async Task Runtime_module_tampering_is_rejected_and_idle_workers_are_evicted()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        var original = environment.ProbeModule;
        var copiedDirectory = Path.Combine(environment.ScratchDirectory, "modules", "probe-copy");
        Directory.CreateDirectory(copiedDirectory);
        foreach (var fileName in new[] { original.ManifestFileName, original.ScriptFileName })
        {
            File.Copy(Path.Combine(original.ModuleDirectory, fileName), Path.Combine(copiedDirectory, fileName));
        }

        var descriptor = original with { ModuleDirectory = copiedDirectory };
        await using var host = new PowerShellHost(environment.CreateOptions(), [descriptor]);

        var warm = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("warm")))));
        Assert.Equal(PowerShellInvocationStatus.Succeeded, warm.Status);
        Assert.Equal(1, host.GetHealth().RunningWorkers);

        await File.AppendAllTextAsync(
            Path.Combine(copiedDirectory, descriptor.ScriptFileName),
            "\n# tampered\n",
            new UTF8Encoding(false));

        var tampered = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString("tampered")))));
        Assert.Equal(PowerShellInvocationStatus.Rejected, tampered.Status);
        Assert.Equal("module_integrity_mismatch", tampered.ErrorCode);
        Assert.False(tampered.OutcomeUncertain);
        Assert.True(tampered.IsRetrySafe);
        Assert.Equal(0, host.GetHealth().RunningWorkers);
    }

    [Fact]
    public async Task Blocked_child_process_network_script_and_filesystem_operations_are_rejected()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        var policyScript = """
            Set-StrictMode -Version Latest
            function Test-NovaPolicyChildProcess {
                [CmdletBinding()]
                [OutputType([pscustomobject])]
                param()
                $commandName = 'Start' + '-Process'
                & $commandName -FilePath 'cmd.exe' -ArgumentList '/c', 'exit 0'
                [pscustomobject]@{ schemaVersion = 1 }
            }
            function Test-NovaPolicyNetwork {
                [CmdletBinding()]
                [OutputType([pscustomobject])]
                param()
                $commandName = 'Invoke-Web' + 'Request'
                & $commandName -Uri 'http://127.0.0.1:9/' -TimeoutSec 1
                [pscustomobject]@{ schemaVersion = 1 }
            }
            function Test-NovaPolicyFilesystem {
                [CmdletBinding()]
                [OutputType([pscustomobject])]
                param()
                $commandName = 'Set-' + 'Content'
                & $commandName -LiteralPath (Join-Path $env:TEMP 'nova-policy-should-not-exist.txt') -Value 'blocked'
                [pscustomobject]@{ schemaVersion = 1 }
            }
            function Test-NovaPolicyScriptExecution {
                [CmdletBinding()]
                [OutputType([pscustomobject])]
                param()
                $commandName = 'Invoke-' + 'Expression'
                & $commandName '1 + 1'
                [pscustomobject]@{ schemaVersion = 1 }
            }
            Export-ModuleMember -Function @(
                'Test-NovaPolicyChildProcess',
                'Test-NovaPolicyNetwork',
                'Test-NovaPolicyFilesystem',
                'Test-NovaPolicyScriptExecution'
            )
            """;
        var functionNames = new[]
        {
            "Test-NovaPolicyChildProcess",
            "Test-NovaPolicyNetwork",
            "Test-NovaPolicyFilesystem",
            "Test-NovaPolicyScriptExecution"
        };
        var functions = functionNames
            .Select(name => new ApprovedPowerShellFunction(
                name,
                [],
                [new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer)]))
            .ToArray();
        using var module = TemporaryTestModule.Create(environment.ScratchDirectory, "nova.test.policy", policyScript, functions);
        await using var host = new PowerShellHost(environment.CreateOptions(), [module.Descriptor]);

        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Test-NovaPolicyChildProcess"] = "child_process_blocked",
            ["Test-NovaPolicyNetwork"] = "network_blocked",
            ["Test-NovaPolicyFilesystem"] = "filesystem_write_blocked",
            ["Test-NovaPolicyScriptExecution"] = "script_execution_blocked"
        };

        foreach (var (function, errorCode) in expected)
        {
            var result = await host.InvokeAsync(new PowerShellInvocationRequest(
                "nova.test.policy",
                function,
                new Dictionary<string, PowerShellParameterValue>()));
            Assert.Equal(PowerShellInvocationStatus.Rejected, result.Status);
            Assert.Equal(errorCode, result.ErrorCode);
            Assert.Null(result.Data);
            Assert.False(result.OutcomeUncertain);
            Assert.True(result.IsRetrySafe);
            Assert.DoesNotContain("nova_policy", result.SafeMessage, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(environment.ScratchDirectory, "nova-policy-should-not-exist.txt")));
        Assert.Equal(1, host.GetHealth().TotalWorkerStarts);
        Assert.Equal(0, host.GetHealth().WorkerRecycleCount);
        Assert.Equal(1, host.GetHealth().RunningWorkers);
    }

    [Fact]
    public async Task Audit_events_are_privacy_safe_and_exclude_payloads_and_secrets()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        var sink = new CapturingAuditSink();
        await using var host = environment.CreateProbeHost(auditSink: sink);

        const string echoSecret = "AUDIT-SECRET-ECHO-42";
        const string failureSecret = "AUDIT-SECRET-FAIL-99";
        var success = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Get-NovaHostProbeEcho",
            PowerShellTestEnvironment.Parameters(("Text", PowerShellParameterValue.FromString(echoSecret)))));
        var failure = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest(
            "Test-NovaHostProbeFailure",
            PowerShellTestEnvironment.Parameters(("Message", PowerShellParameterValue.FromString(failureSecret)))));
        var stream = await host.InvokeAsync(PowerShellTestEnvironment.ProbeRequest("Write-NovaHostProbeStream"));

        Assert.Equal(PowerShellInvocationStatus.Succeeded, success.Status);
        Assert.Equal(PowerShellInvocationStatus.Failed, failure.Status);
        Assert.Equal(PowerShellInvocationStatus.Succeeded, stream.Status);
        Assert.Equal(3, sink.Drafts.Count);

        var combined = string.Join(
            "\n",
            sink.Drafts.Select(draft =>
                string.Join(
                    "|",
                    new[]
                    {
                        draft.Category,
                        draft.Action,
                        draft.Status.ToString(),
                        draft.Severity.ToString(),
                        draft.Actor ?? string.Empty,
                        draft.TargetSummary ?? string.Empty,
                        draft.CorrelationId ?? string.Empty,
                        string.Join(
                            ";",
                            (draft.Metadata ?? new Dictionary<string, string>()).Select(entry => $"{entry.Key}={entry.Value}"))
                    })));
        Assert.DoesNotContain(echoSecret, combined, StringComparison.Ordinal);
        Assert.DoesNotContain(failureSecret, combined, StringComparison.Ordinal);
        Assert.DoesNotContain("probe-warning-secret-value", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("schemaVersion", combined, StringComparison.Ordinal);

        Assert.All(sink.Drafts, draft =>
        {
            Assert.Equal("powershell", draft.Category);
            Assert.Equal("powershell.invocation", draft.Action);
            Assert.Equal("system", draft.Actor);
            Assert.NotNull(draft.Metadata);
            Assert.Equal("nova.host.probe", draft.Metadata["moduleId"]);
            Assert.Equal("1.0.0", draft.Metadata["moduleVersion"]);
        });
        Assert.Equal(success.CorrelationId, sink.Drafts[0].CorrelationId);
        Assert.Equal(ActivityStatus.Succeeded, sink.Drafts[0].Status);
        Assert.Equal(ActivitySeverity.Information, sink.Drafts[0].Severity);
        Assert.Equal("nova.host.probe/Get-NovaHostProbeEcho", sink.Drafts[0].TargetSummary);
        Assert.Equal(ActivityStatus.Failed, sink.Drafts[1].Status);
        Assert.Equal(ActivitySeverity.Error, sink.Drafts[1].Severity);
        Assert.Equal("function_failed", sink.Drafts[1].Metadata!["errorCode"]);
        Assert.Equal(ActivityStatus.Succeeded, sink.Drafts[2].Status);
        Assert.Equal("1", sink.Drafts[2].Metadata!["warningCount"]);
    }

    [Fact]
    public void Probe_module_exports_match_the_declared_allowlist()
    {
        var probe = PowerShellHostAssets.GetPackagedProbeModule();
        Assert.Equal(ProbeFunctions, probe.Functions.Select(function => function.FunctionId).ToArray());
    }

    private sealed class CapturingAuditSink : IPowerShellHostAuditSink
    {
        private readonly object _gate = new();
        private readonly List<ActivityEventDraft> _drafts = [];

        public IReadOnlyList<ActivityEventDraft> Drafts
        {
            get
            {
                lock (_gate)
                {
                    return _drafts.ToArray();
                }
            }
        }

        public Task RecordAsync(ActivityEventDraft draft, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                _drafts.Add(draft);
            }

            return Task.CompletedTask;
        }
    }
}
