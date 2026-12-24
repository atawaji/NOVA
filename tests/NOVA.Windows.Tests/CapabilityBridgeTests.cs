using NOVA.Contracts.Execution;
using NOVA.Contracts.Windows;
using NOVA.Windows.Capabilities;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class CapabilityBridgeTests
{
    [Fact]
    public async Task SystemInfo_bridge_maps_success_to_typed_outputs()
    {
        var adapter = FakeSystemInfoAdapter.Success();
        var bridge = new SystemInfoCapability(adapter);

        var result = await bridge.ExecuteAsync(
            Request("system.info.read", "1.0.0", Parameters()),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Succeeded, result.Disposition);
        Assert.Equal("10.0.26300", result.Outputs["osVersion"].StringValue);
        Assert.Equal("Windows", result.Outputs["platform"].StringValue);
        Assert.False(result.Outputs.ContainsKey("architecture"));
        Assert.Equal(1, adapter.Calls);
    }

    [Fact]
    public async Task SystemInfo_bridge_forwards_include_architecture_and_validates_it()
    {
        var adapter = FakeSystemInfoAdapter.Success(architecture: "x64");
        var bridge = new SystemInfoCapability(adapter);

        var result = await bridge.ExecuteAsync(
            Request(
                "system.info.read",
                "1.0.0",
                Parameters(("includeArchitecture", PlanParameterValue.FromBoolean(true)))),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Succeeded, result.Disposition);
        Assert.Equal("x64", result.Outputs["architecture"].StringValue);
        Assert.Single(adapter.Requests);
        Assert.True(adapter.Requests[0].IncludeArchitecture);

        var wrongType = await bridge.ExecuteAsync(
            Request(
                "system.info.read",
                "1.0.0",
                Parameters(("includeArchitecture", PlanParameterValue.FromString("true")))),
            CancellationToken.None);
        var extra = await bridge.ExecuteAsync(
            Request(
                "system.info.read",
                "1.0.0",
                Parameters(("unknown", PlanParameterValue.FromBoolean(true)))),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Failed, wrongType.Disposition);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, wrongType.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, extra.ErrorCode);
        Assert.Equal(1, adapter.Calls);
    }

    [Fact]
    public async Task SystemInfo_bridge_rejects_mismatched_request_and_invalid_output()
    {
        var adapter = FakeSystemInfoAdapter.Success();
        var bridge = new SystemInfoCapability(adapter);

        var mismatch = await bridge.ExecuteAsync(
            Request("other.capability", "1.0.0", Parameters()),
            CancellationToken.None);
        var empty = await new SystemInfoCapability(FakeSystemInfoAdapter.Success(osVersion: " "))
            .ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), CancellationToken.None);
        var missingArchitecture = await new SystemInfoCapability(FakeSystemInfoAdapter.Success(architecture: null))
            .ExecuteAsync(
                Request(
                    "system.info.read",
                    "1.0.0",
                    Parameters(("includeArchitecture", PlanParameterValue.FromBoolean(true)))),
                CancellationToken.None);

        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, mismatch.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.OutputInvalid, empty.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.OutputInvalid, missingArchitecture.ErrorCode);
        Assert.Equal(0, adapter.Calls);
    }

    [Fact]
    public async Task SystemInfo_bridge_maps_adapter_outcomes_and_exceptions()
    {
        var unsupported = await new SystemInfoCapability(FakeSystemInfoAdapterFor(
            new SystemInfoResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.ApiUnavailable,
                    "API unavailable.")
            })).ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), CancellationToken.None);
        var uncertain = await new SystemInfoCapability(FakeSystemInfoAdapterFor(
            new SystemInfoResult
            {
                Outcome = WindowsAdapterOutcome.Uncertain("outcome_unknown", "uncertain")
            })).ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), CancellationToken.None);
        var throwing = await new SystemInfoCapability(new FakeSystemInfoAdapter(
            (_, _) => throw new InvalidOperationException("raw secret")))
            .ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), CancellationToken.None);
        var nullResult = await new SystemInfoCapability(new FakeSystemInfoAdapter(
            (_, _) => Task.FromResult<SystemInfoResult>(null!)))
            .ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), CancellationToken.None);
        var cancelled = await new SystemInfoCapability(FakeSystemInfoAdapterFor(
            new SystemInfoResult { Outcome = WindowsAdapterOutcome.Cancelled() }))
            .ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Failed, unsupported.Disposition);
        Assert.Equal(WindowsAdapterErrorCodes.ApiUnavailable, unsupported.ErrorCode);
        Assert.Equal(CapabilityStepDisposition.OutcomeUnknown, uncertain.Disposition);
        Assert.Equal(WindowsAdapterErrorCodes.OsError, throwing.ErrorCode);
        Assert.DoesNotContain("secret", throwing.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(WindowsAdapterErrorCodes.OutputInvalid, nullResult.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.Cancelled, cancelled.ErrorCode);
    }

    [Fact]
    public async Task SystemInfo_bridge_propagates_requested_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var bridge = new SystemInfoCapability(FakeSystemInfoAdapterFor(
            new SystemInfoResult { Outcome = WindowsAdapterOutcome.Cancelled() }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            bridge.ExecuteAsync(Request("system.info.read", "1.0.0", Parameters()), cancellation.Token));
    }

    [Fact]
    public async Task ApplicationLaunch_bridge_resolves_and_maps_success()
    {
        var resolver = FakeApplicationResolver.Fixed();
        var adapter = FakeApplicationLifecycleAdapter.Success();
        var bridge = new ApplicationLaunchCapability(resolver, adapter);

        var result = await bridge.ExecuteAsync(
            Request(
                "application.launch",
                "1.0.0",
                Parameters(("application", PlanParameterValue.FromString("  notepad  ")))),
            CancellationToken.None);

        Assert.Equal(CapabilityStepDisposition.Succeeded, result.Disposition);
        Assert.True(result.Outputs["launched"].BooleanValue);
        Assert.Equal("notepad", result.Outputs["application"].StringValue);
        Assert.Single(resolver.Requests);
        Assert.Equal("notepad", resolver.Requests[0]);
        Assert.Single(adapter.Requests);
        Assert.Equal("notepad", adapter.Requests[0].ApplicationId);
        Assert.Equal(@"C:\Windows\System32\notepad.exe", adapter.Requests[0].ExecutablePath);
    }

    [Fact]
    public async Task ApplicationLaunch_bridge_rejects_invalid_parameters_and_unresolved_applications()
    {
        var resolver = new FakeApplicationResolver(_ => new ApplicationResolutionResult(
            false,
            null,
            null,
            WindowsAdapterErrorCodes.NotFound,
            "Not approved."));
        var adapter = FakeApplicationLifecycleAdapter.Success();
        var bridge = new ApplicationLaunchCapability(resolver, adapter);

        var missing = await bridge.ExecuteAsync(
            Request("application.launch", "1.0.0", Parameters()),
            CancellationToken.None);
        var wrongType = await bridge.ExecuteAsync(
            Request(
                "application.launch",
                "1.0.0",
                Parameters(("application", PlanParameterValue.FromBoolean(true)))),
            CancellationToken.None);
        var blank = await bridge.ExecuteAsync(
            Request(
                "application.launch",
                "1.0.0",
                Parameters(("application", PlanParameterValue.FromString("   ")))),
            CancellationToken.None);
        var extra = await bridge.ExecuteAsync(
            Request(
                "application.launch",
                "1.0.0",
                Parameters(
                    ("application", PlanParameterValue.FromString("notepad")),
                    ("arguments", PlanParameterValue.FromString("-x")))),
            CancellationToken.None);
        var unresolved = await bridge.ExecuteAsync(
            Request(
                "application.launch",
                "1.0.0",
                Parameters(("application", PlanParameterValue.FromString("powershell")))),
            CancellationToken.None);

        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, missing.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, wrongType.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, blank.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, extra.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.NotFound, unresolved.ErrorCode);
        Assert.Single(resolver.Requests);
        Assert.Equal(0, adapter.Calls);
    }

    [Fact]
    public async Task ApplicationLaunch_bridge_maps_adapter_outcomes()
    {
        var failure = await BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Failure("launch_failed", "No start."),
            ApplicationId = "notepad"
        }).ExecuteAsync(AppRequest("notepad"), CancellationToken.None);
        var notLaunched = await BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Success("Started."),
            Launched = false,
            ApplicationId = "notepad"
        }).ExecuteAsync(AppRequest("notepad"), CancellationToken.None);
        var missingId = await BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Success("Started."),
            Launched = true,
            ApplicationId = " "
        }).ExecuteAsync(AppRequest("notepad"), CancellationToken.None);
        var mismatchedId = await BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Success("Started."),
            Launched = true,
            ApplicationId = "calculator"
        }).ExecuteAsync(AppRequest("notepad"), CancellationToken.None);
        var uncertain = await BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Uncertain("outcome_unknown", "Uncertain.")
        }).ExecuteAsync(AppRequest("notepad"), CancellationToken.None);
        var unsupported = await BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Unsupported(
                WindowsAdapterErrorCodes.UnsupportedPlatform,
                "Not on Windows.")
        }).ExecuteAsync(AppRequest("notepad"), CancellationToken.None);
        var throwing = await new ApplicationLaunchCapability(
                FakeApplicationResolver.Fixed(),
                new FakeApplicationLifecycleAdapter((_, _) => throw new InvalidOperationException("secret")))
            .ExecuteAsync(AppRequest("notepad"), CancellationToken.None);

        Assert.Equal(WindowsAdapterErrorCodes.LaunchFailed, failure.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.LaunchFailed, notLaunched.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.OutputInvalid, missingId.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.OutputInvalid, mismatchedId.ErrorCode);
        Assert.Equal(CapabilityStepDisposition.OutcomeUnknown, uncertain.Disposition);
        Assert.Equal(CapabilityStepDisposition.Failed, unsupported.Disposition);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, unsupported.ErrorCode);
        Assert.Equal(CapabilityStepDisposition.OutcomeUnknown, throwing.Disposition);
    }

    [Fact]
    public async Task ApplicationLaunch_bridge_propagates_requested_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var bridge = BridgeFor(new ApplicationLaunchResult
        {
            Outcome = WindowsAdapterOutcome.Cancelled()
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            bridge.ExecuteAsync(AppRequest("notepad"), cancellation.Token));
    }

    private static ApplicationLaunchCapability BridgeFor(ApplicationLaunchResult result) =>
        new(
            FakeApplicationResolver.Fixed(),
            new FakeApplicationLifecycleAdapter((_, _) => Task.FromResult(result)));

    private static CapabilityStepRequest AppRequest(string application) =>
        Request(
            "application.launch",
            "1.0.0",
            Parameters(("application", PlanParameterValue.FromString(application))));

    private static FakeSystemInfoAdapter FakeSystemInfoAdapterFor(SystemInfoResult result) =>
        new((_, _) => Task.FromResult(result));

    private static CapabilityStepRequest Request(
        string capabilityId,
        string version,
        IReadOnlyDictionary<string, PlanParameterValue> parameters) =>
        new(
            "step-1",
            capabilityId,
            version,
            new string('a', 64),
            "correlation-1",
            "local-user",
            parameters);

    private static IReadOnlyDictionary<string, PlanParameterValue> Parameters(
        params (string Name, PlanParameterValue Value)[] entries)
    {
        var values = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        foreach (var (name, value) in entries)
        {
            values[name] = value;
        }

        return values;
    }
}
