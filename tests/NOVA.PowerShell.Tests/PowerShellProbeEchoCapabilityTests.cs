using System.Text.Json;
using NOVA.Contracts.Automation;
using NOVA.Contracts.Execution;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellProbeEchoCapabilityTests
{
    [Fact]
    public async Task Bridge_maps_typed_echo_parameters_and_success_outputs()
    {
        var host = new FakePowerShellHost();
        var bridge = new PowerShellProbeEchoCapability(host);

        var result = await bridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(
                    ("text", PlanParameterValue.FromString("  NOVA host  ")),
                    ("repeat", PlanParameterValue.FromInteger(2))),
                correlationId: "corr-probe-1"),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Succeeded, result.Disposition);
        Assert.Equal(1, result.Outputs["schemaVersion"].IntegerValue);
        Assert.Equal("NOVA host", result.Outputs["text"].StringValue);
        Assert.Equal(2, result.Outputs["repeat"].IntegerValue);
        Assert.Equal(18, result.Outputs["length"].IntegerValue);
        Assert.Equal(4, result.Outputs.Count);

        var request = Assert.Single(host.Requests);
        Assert.Equal(PowerShellHostAssets.PackagedProbeModuleId, request.ModuleId);
        Assert.Equal("Get-NovaHostProbeEcho", request.FunctionId);
        Assert.Equal("corr-probe-1", request.CorrelationId);
        Assert.Null(request.TimeoutMilliseconds);
        Assert.Equal(2, request.Parameters.Count);
        Assert.Equal(PowerShellValueKind.String, request.Parameters["Text"].Kind);
        Assert.Equal("  NOVA host  ", request.Parameters["Text"].StringValue);
        Assert.Equal(PowerShellValueKind.Integer, request.Parameters["Repeat"].Kind);
        Assert.Equal(2, request.Parameters["Repeat"].IntegerValue);

        var defaultRepeat = await bridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("hello")))),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Succeeded, defaultRepeat.Disposition);
        Assert.Equal(1, defaultRepeat.Outputs["repeat"].IntegerValue);
        Assert.Equal(5, defaultRepeat.Outputs["length"].IntegerValue);
        Assert.Equal(2, host.Requests.Count);
        Assert.False(host.Requests[1].Parameters.ContainsKey("Repeat"));
    }

    [Fact]
    public async Task Bridge_rejects_invalid_requests_before_calling_host()
    {
        var valid = PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("hello")));
        var tooLong = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromString(new string('a', 513))));
        var wrongTextKind = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromBoolean(true)));
        var missingTextValue = PowerShellProbeTestData.Parameters(
            ("text", new PlanParameterValue { Kind = PlanParameterKind.String, StringValue = null }));
        var wrongRepeatKind = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromString("hello")),
            ("repeat", PlanParameterValue.FromString("2")));
        var missingRepeatValue = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromString("hello")),
            ("repeat", new PlanParameterValue { Kind = PlanParameterKind.Integer, IntegerValue = null }));
        var repeatTooLow = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromString("hello")),
            ("repeat", PlanParameterValue.FromInteger(0)));
        var repeatTooHigh = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromString("hello")),
            ("repeat", PlanParameterValue.FromInteger(6)));
        var nullValue = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal)
        {
            ["text"] = null!
        };
        var extraParameter = PowerShellProbeTestData.Parameters(
            ("text", PlanParameterValue.FromString("hello")),
            ("rawCommand", PlanParameterValue.FromString("whoami")));

        var requests = new (string Name, CapabilityStepRequest Request)[]
        {
            ("wrong id", PowerShellProbeTestData.Request("other.capability", "1.0.0", valid)),
            ("wrong version", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, "2.0.0", valid)),
            ("null parameters", new CapabilityStepRequest("step-1", PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, "plan-hash", "corr-1", "local-user", null!)),
            ("missing text", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal))),
            ("empty text", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString(string.Empty))))),
            ("long text", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, tooLong)),
            ("text wrong kind", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, wrongTextKind)),
            ("text missing value", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, missingTextValue)),
            ("repeat wrong kind", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, wrongRepeatKind)),
            ("repeat missing value", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, missingRepeatValue)),
            ("repeat too low", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, repeatTooLow)),
            ("repeat too high", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, repeatTooHigh)),
            ("null value", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, nullValue)),
            ("extra parameter", PowerShellProbeTestData.Request(PowerShellProbeEchoCapability.CapabilityIdValue, PowerShellProbeEchoCapability.CapabilityVersionValue, extraParameter))
        };

        foreach (var (name, request) in requests)
        {
            var host = new FakePowerShellHost();
            var bridge = new PowerShellProbeEchoCapability(host);

            var result = await bridge.ExecuteAsync(request, CancellationToken.None);

            Assert.True(result.Disposition == CapabilityStepDisposition.Failed, name);
            Assert.True(result.ErrorCode == "invalid_request", name);
            Assert.Empty(result.Outputs);
            Assert.Equal(0, host.Calls);
            Assert.DoesNotContain("whoami", result.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad correlation")]
    [InlineData("bad!correlation")]
    [InlineData("01234567890123456789012345678901234567890123456789012345678901234")]
    public async Task Bridge_generates_a_valid_correlation_when_request_correlation_is_invalid(string invalidCorrelation)
    {
        var host = new FakePowerShellHost();
        var bridge = new PowerShellProbeEchoCapability(host);

        var result = await bridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("correlation"))),
                correlationId: invalidCorrelation),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Succeeded, result.Disposition);
        var sent = Assert.Single(host.Requests);
        Assert.NotNull(sent.CorrelationId);
        Assert.Matches("^[A-Za-z0-9._:-]{1,64}$", sent.CorrelationId);
        Assert.NotEqual(invalidCorrelation, sent.CorrelationId);
    }

    [Fact]
    public async Task Bridge_preserves_valid_correlation_and_rejects_wrong_host_identity_or_output_shape()
    {
        const string validCorrelation = "Step_1.2:abc-DEF";
        var preservedHost = new FakePowerShellHost();
        var preservedBridge = new PowerShellProbeEchoCapability(preservedHost);
        var preserved = await preservedBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("identity"))),
                correlationId: validCorrelation),
            CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Succeeded, preserved.Disposition);
        Assert.Equal(validCorrelation, Assert.Single(preservedHost.Requests).CorrelationId);

        var invalidResults = new (string Name, Func<PowerShellInvocationRequest, PowerShellInvocationResult> Factory)[]
        {
            ("wrong correlation", request => PowerShellProbeTestData.Success(request, correlationId: "other")),
            ("wrong schema version", request => PowerShellProbeTestData.Success(request, schemaVersion: "2")),
            ("wrong module id", request => PowerShellProbeTestData.Success(request, moduleId: "nova.other")),
            ("wrong module version", request => PowerShellProbeTestData.Success(request, moduleVersion: "9.9.9")),
            ("wrong function id", request => PowerShellProbeTestData.Success(request, functionId: "Test-NovaHostProbeDelay")),
            ("null data", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: null)),
            ("missing field", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":1}"""))),
            ("extra field", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":1,"length":5,"extra":true}"""))),
            ("duplicate field", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":1,"repeat":1,"length":5}"""))),
            ("schema version two", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":2,"text":"hello","repeat":1,"length":5}"""))),
            ("text wrong type", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":5,"repeat":1,"length":5}"""))),
            ("text mismatch", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"other","repeat":1,"length":5}"""))),
            ("untrimmed text", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello ","repeat":1,"length":6}"""))),
            ("repeat mismatch", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":2,"length":10}"""))),
            ("repeat wrong type", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":"1","length":5}"""))),
            ("length mismatch", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":1,"length":6}"""))),
            ("length wrong type", request => PowerShellProbeTestData.Success(request, useExplicitData: true, data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"hello","repeat":1,"length":5.5}""")))
        };

        foreach (var (name, factory) in invalidResults)
        {
            var host = new FakePowerShellHost((request, _) => Task.FromResult(factory(request)));
            var bridge = new PowerShellProbeEchoCapability(host);
            var result = await bridge.ExecuteAsync(
                PowerShellProbeTestData.Request(
                    PowerShellProbeEchoCapability.CapabilityIdValue,
                    PowerShellProbeEchoCapability.CapabilityVersionValue,
                    PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("  hello  ")))),
                CancellationToken.None);

            Assert.True(result.Disposition == CapabilityStepDisposition.Failed, name);
            Assert.True(result.ErrorCode == "powershell_host_result_invalid", name);
            Assert.Empty(result.Outputs);
            Assert.Equal(1, host.Calls);
        }

        var whitespaceHost = new FakePowerShellHost((request, _) => Task.FromResult(
            PowerShellProbeTestData.Success(
                request,
                useExplicitData: true,
                data: PowerShellProbeTestData.Json("""{"schemaVersion":1,"text":"","repeat":1,"length":0}"""))));
        var whitespaceBridge = new PowerShellProbeEchoCapability(whitespaceHost);
        var whitespaceResult = await whitespaceBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("   ")))),
            CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Failed, whitespaceResult.Disposition);
        Assert.Equal("powershell_host_result_invalid", whitespaceResult.ErrorCode);
    }

    [Fact]
    public async Task Bridge_maps_failure_statuses_and_uncertainty_safely()
    {
        var cases = new (string Name, PowerShellInvocationStatus Status, bool Uncertain, string HostCode, CapabilityStepDisposition Expected, string ExpectedCode)[]
        {
            ("rejected", PowerShellInvocationStatus.Rejected, false, "request_invalid", CapabilityStepDisposition.Failed, "request_invalid"),
            ("rejected uncertain flag", PowerShellInvocationStatus.Rejected, true, "request_invalid", CapabilityStepDisposition.Failed, "request_invalid"),
            ("failed", PowerShellInvocationStatus.Failed, false, "function_failed", CapabilityStepDisposition.Failed, "function_failed"),
            ("failed uncertain", PowerShellInvocationStatus.Failed, true, "worker_crashed", CapabilityStepDisposition.OutcomeUnknown, "worker_crashed"),
            ("cancelled", PowerShellInvocationStatus.Cancelled, false, "invocation_cancelled", CapabilityStepDisposition.Failed, "invocation_cancelled"),
            ("cancelled uncertain", PowerShellInvocationStatus.Cancelled, true, "invocation_cancelled", CapabilityStepDisposition.OutcomeUnknown, "invocation_cancelled"),
            ("timed out", PowerShellInvocationStatus.TimedOut, false, "invocation_timeout", CapabilityStepDisposition.Failed, "invocation_timeout"),
            ("timed out uncertain", PowerShellInvocationStatus.TimedOut, true, "invocation_timeout", CapabilityStepDisposition.OutcomeUnknown, "invocation_timeout"),
            ("unsupported status", (PowerShellInvocationStatus)999, false, "code", CapabilityStepDisposition.Failed, "powershell_host_result_invalid"),
            ("unsupported status uncertain", (PowerShellInvocationStatus)999, true, "code", CapabilityStepDisposition.OutcomeUnknown, "powershell_host_result_invalid")
        };

        foreach (var (name, status, uncertain, hostCode, expected, expectedCode) in cases)
        {
            var host = new FakePowerShellHost((request, _) => Task.FromResult(
                PowerShellProbeTestData.Failure(request, status, uncertain, hostCode, "Safe host message.")));
            var bridge = new PowerShellProbeEchoCapability(host);

            var result = await bridge.ExecuteAsync(
                PowerShellProbeTestData.Request(
                    PowerShellProbeEchoCapability.CapabilityIdValue,
                    PowerShellProbeEchoCapability.CapabilityVersionValue,
                    PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("status")))),
                CancellationToken.None);

            Assert.True(result.Disposition == expected, name);
            Assert.True(result.ErrorCode == expectedCode, $"{name}: {result.ErrorCode}");
            Assert.Empty(result.Outputs);
        }

        var unsafeCodeHost = new FakePowerShellHost((request, _) => Task.FromResult(
            PowerShellProbeTestData.Failure(
                request,
                PowerShellInvocationStatus.Failed,
                outcomeUncertain: false,
                errorCode: "bad code! secret-token",
                safeMessage: "\u0001" + new string('x', 400))));
        var unsafeCodeBridge = new PowerShellProbeEchoCapability(unsafeCodeHost);
        var sanitized = await unsafeCodeBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("status")))),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Failed, sanitized.Disposition);
        Assert.Equal("host_failed", sanitized.ErrorCode);
        Assert.InRange((sanitized.Message ?? string.Empty).Length, 1, 240);
        Assert.DoesNotContain('\u0001', sanitized.Message ?? string.Empty);
        Assert.DoesNotContain("secret-token", sanitized.Message ?? string.Empty, StringComparison.Ordinal);

        var blankMessageHost = new FakePowerShellHost((request, _) => Task.FromResult(
            PowerShellProbeTestData.Failure(request, PowerShellInvocationStatus.Rejected, outcomeUncertain: false, errorCode: "", safeMessage: " ")));
        var blankMessageBridge = new PowerShellProbeEchoCapability(blankMessageHost);
        var fallback = await blankMessageBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("status")))),
            CancellationToken.None);
        Assert.Equal("host_rejected", fallback.ErrorCode);
        Assert.Equal("The PowerShell host rejected the probe invocation.", fallback.Message);
    }

    [Fact]
    public async Task Bridge_redacts_unexpected_exceptions_and_propagates_requested_cancellation()
    {
        var throwingHost = new FakePowerShellHost((_, _) =>
            throw new InvalidOperationException("raw secret exception detail"));
        var throwingBridge = new PowerShellProbeEchoCapability(throwingHost);
        var failed = await throwingBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("exception")))),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Failed, failed.Disposition);
        Assert.Equal("powershell_host_failed", failed.ErrorCode);
        Assert.Empty(failed.Outputs);
        Assert.DoesNotContain("raw secret", failed.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var nullHost = new FakePowerShellHost((_, _) => Task.FromResult<PowerShellInvocationResult>(null!));
        var nullBridge = new PowerShellProbeEchoCapability(nullHost);
        var missing = await nullBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("null")))),
            CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Failed, missing.Disposition);
        Assert.Equal("powershell_host_result_invalid", missing.ErrorCode);

        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        var neverCalledHost = new FakePowerShellHost((_, _) => throw new InvalidOperationException("should not run"));
        var preCancelledBridge = new PowerShellProbeEchoCapability(neverCalledHost);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preCancelledBridge.ExecuteAsync(
            PowerShellProbeTestData.Request(
                PowerShellProbeEchoCapability.CapabilityIdValue,
                PowerShellProbeEchoCapability.CapabilityVersionValue,
                PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("cancel")))),
            preCancelled.Token));
        Assert.Equal(0, neverCalledHost.Calls);

        using var returnedCancelledSource = new CancellationTokenSource();
        var returnedCancelledRequest = PowerShellProbeTestData.Request(
            PowerShellProbeEchoCapability.CapabilityIdValue,
            PowerShellProbeEchoCapability.CapabilityVersionValue,
            PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("cancel"))));
        var returningCancelledHost = new FakePowerShellHost((request, _) =>
        {
            returnedCancelledSource.Cancel();
            return Task.FromResult(
                PowerShellProbeTestData.Failure(request, PowerShellInvocationStatus.Cancelled, outcomeUncertain: true));
        });
        var returningCancelledBridge = new PowerShellProbeEchoCapability(returningCancelledHost);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => returningCancelledBridge.ExecuteAsync(
            returnedCancelledRequest,
            returnedCancelledSource.Token));
        Assert.Equal(1, returningCancelledHost.Calls);

        using var thrownCancelledSource = new CancellationTokenSource();
        var thrownCancelledHost = new FakePowerShellHost((_, _) =>
        {
            thrownCancelledSource.Cancel();
            return Task.FromException<PowerShellInvocationResult>(new OperationCanceledException(thrownCancelledSource.Token));
        });
        var thrownCancelledBridge = new PowerShellProbeEchoCapability(thrownCancelledHost);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => thrownCancelledBridge.ExecuteAsync(
            returnedCancelledRequest,
            thrownCancelledSource.Token));
        Assert.Equal(1, thrownCancelledHost.Calls);
    }

    [Fact]
    public async Task Bridge_lazily_creates_host_caches_it_and_maps_unavailable_failures()
    {
        var factoryCalls = 0;
        var failFactory = true;
        var host = new FakePowerShellHost();
        var bridge = new PowerShellProbeEchoCapability(() =>
        {
            factoryCalls++;
            if (failFactory)
            {
                throw new PowerShellHostConfigurationException("raw missing runtime path");
            }

            return host;
        });

        var request = PowerShellProbeTestData.Request(
            PowerShellProbeEchoCapability.CapabilityIdValue,
            PowerShellProbeEchoCapability.CapabilityVersionValue,
            PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("lazy"))));

        Assert.Equal(0, factoryCalls);
        var unavailable = await bridge.ExecuteAsync(request, CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Failed, unavailable.Disposition);
        Assert.Equal("powershell_host_unavailable", unavailable.ErrorCode);
        Assert.DoesNotContain("raw missing", unavailable.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, factoryCalls);
        Assert.Equal(0, host.Calls);

        failFactory = false;
        var available = await bridge.ExecuteAsync(request, CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Succeeded, available.Disposition);
        Assert.Equal(2, factoryCalls);
        Assert.Equal(1, host.Calls);

        var cached = await bridge.ExecuteAsync(request, CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Succeeded, cached.Disposition);
        Assert.Equal(2, factoryCalls);
        Assert.Equal(2, host.Calls);

        var nullFactoryBridge = new PowerShellProbeEchoCapability(() => null!);
        var nullHostResult = await nullFactoryBridge.ExecuteAsync(request, CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Failed, nullHostResult.Disposition);
        Assert.Equal("powershell_host_unavailable", nullHostResult.ErrorCode);
    }

    [Fact]
    public async Task Bridge_disposes_only_owned_hosts_and_rejects_calls_after_dispose()
    {
        var owned = new FakePowerShellHost();
        var ownedFactoryCalls = 0;
        var ownedBridge = new PowerShellProbeEchoCapability(() =>
        {
            ownedFactoryCalls++;
            return owned;
        });
        var request = PowerShellProbeTestData.Request(
            PowerShellProbeEchoCapability.CapabilityIdValue,
            PowerShellProbeEchoCapability.CapabilityVersionValue,
            PowerShellProbeTestData.Parameters(("text", PlanParameterValue.FromString("dispose"))));
        Assert.Equal(CapabilityStepDisposition.Succeeded, (await ownedBridge.ExecuteAsync(request, CancellationToken.None)).Disposition);

        await ownedBridge.DisposeAsync();
        Assert.Equal(1, owned.DisposeCount);
        await ownedBridge.DisposeAsync();
        Assert.Equal(1, owned.DisposeCount);
        var afterDispose = await ownedBridge.ExecuteAsync(request, CancellationToken.None);
        Assert.Equal(CapabilityStepDisposition.Failed, afterDispose.Disposition);
        Assert.Equal("powershell_host_unavailable", afterDispose.ErrorCode);
        Assert.Equal(1, ownedFactoryCalls);

        var injected = new FakePowerShellHost();
        var injectedBridge = new PowerShellProbeEchoCapability(injected);
        Assert.Equal(CapabilityStepDisposition.Succeeded, (await injectedBridge.ExecuteAsync(request, CancellationToken.None)).Disposition);
        await injectedBridge.DisposeAsync();
        Assert.Equal(0, injected.DisposeCount);
    }
}

internal static class PowerShellProbeTestData
{
    public static Dictionary<string, PlanParameterValue> Parameters(
        params (string Name, PlanParameterValue Value)[] entries)
    {
        var values = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        foreach (var (name, value) in entries)
        {
            values[name] = value;
        }

        return values;
    }

    public static CapabilityStepRequest Request(
        string capabilityId,
        string capabilityVersion,
        IReadOnlyDictionary<string, PlanParameterValue>? parameters,
        string correlationId = "corr-1") =>
        new(
            "step-1",
            capabilityId,
            capabilityVersion,
            "plan-hash",
            correlationId,
            "local-user",
            parameters ?? Parameters());

    public static JsonElement Json(string raw) =>
        JsonDocument.Parse(raw).RootElement.Clone();

    public static JsonElement EchoData(string text, int repeat) =>
        JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 1,
            text,
            repeat,
            length = text.Length * repeat
        });

    public static PowerShellInvocationResult Success(
        PowerShellInvocationRequest request,
        string? echoedText = null,
        int? repeat = null,
        string? schemaVersion = null,
        string? correlationId = null,
        string? moduleId = null,
        string? moduleVersion = null,
        string? functionId = null,
        JsonElement? data = null,
        bool useExplicitData = false)
    {
        var inputText = request.Parameters.TryGetValue("Text", out var textValue)
            ? textValue.StringValue ?? string.Empty
            : string.Empty;
        var repeatValue = request.Parameters.TryGetValue("Repeat", out var repeatParameter)
            ? (int)repeatParameter.IntegerValue
            : 1;
        var normalized = echoedText ?? inputText.Trim();
        var effectiveRepeat = repeat ?? repeatValue;
        JsonElement? payload = data;
        if (!useExplicitData && payload is null)
        {
            payload = EchoData(normalized, effectiveRepeat);
        }

        return new PowerShellInvocationResult(
            schemaVersion ?? PowerShellHostContract.CurrentSchemaVersion,
            correlationId ?? request.CorrelationId ?? string.Empty,
            PowerShellInvocationStatus.Succeeded,
            payload,
            Array.Empty<string>(),
            null,
            "Probe completed.",
            DateTimeOffset.UtcNow,
            1.0,
            moduleId ?? PowerShellHostAssets.PackagedProbeModuleId,
            moduleVersion ?? PowerShellHostAssets.PackagedProbeModuleVersion,
            functionId ?? "Get-NovaHostProbeEcho",
            OutcomeUncertain: false,
            IsRetrySafe: true);
    }

    public static PowerShellInvocationResult Failure(
        PowerShellInvocationRequest request,
        PowerShellInvocationStatus status,
        bool outcomeUncertain,
        string? errorCode = "host_failed",
        string? safeMessage = "Host failure.") =>
        new(
            PowerShellHostContract.CurrentSchemaVersion,
            request.CorrelationId ?? string.Empty,
            status,
            null,
            Array.Empty<string>(),
            errorCode,
            safeMessage ?? string.Empty,
            DateTimeOffset.UtcNow,
            1.0,
            PowerShellHostAssets.PackagedProbeModuleId,
            PowerShellHostAssets.PackagedProbeModuleVersion,
            "Get-NovaHostProbeEcho",
            outcomeUncertain,
            !outcomeUncertain);
}

internal sealed class FakePowerShellHost : IPowerShellHost
{
    private readonly Func<PowerShellInvocationRequest, CancellationToken, Task<PowerShellInvocationResult>> _handler;

    public FakePowerShellHost(
        Func<PowerShellInvocationRequest, CancellationToken, Task<PowerShellInvocationResult>>? handler = null)
    {
        _handler = handler ?? ((request, _) =>
            Task.FromResult(PowerShellProbeTestData.Success(request)));
    }

    public List<PowerShellInvocationRequest> Requests { get; } = [];

    public List<CancellationToken> Tokens { get; } = [];

    public int Calls => Requests.Count;

    public int DisposeCount { get; private set; }

    public PowerShellHostHealth Health { get; set; } = new(
        PowerShellHostCircuitState.Closed,
        1,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        null);

    public Task<PowerShellInvocationResult> InvokeAsync(
        PowerShellInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        Tokens.Add(cancellationToken);
        return _handler(request, cancellationToken);
    }

    public PowerShellHostHealth GetHealth() => Health;

    public ValueTask DisposeAsync()
    {
        DisposeCount++;
        return ValueTask.CompletedTask;
    }
}
