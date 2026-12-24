using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Contracts.Windows;
using NOVA.Core.Authorization;
using NOVA.Core.Capabilities;
using NOVA.Core.Execution;
using NOVA.Windows.Capabilities;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsPlanPipelineIntegrationTests
{
    private static readonly CapabilityRuntimeEnvironment WindowsEnvironment = new(
        CapabilityPlatform.Windows,
        new Version(10, 0, 26300),
        CapabilityArchitecture.X64);

    [Fact]
    public async Task SystemInfo_plan_routes_through_registry_authorization_and_executor()
    {
        var systemInfoAdapter = FakeSystemInfoAdapter.Success("10.0.26300", "Windows", "x64");
        var context = CreateContext(new SystemInfoCapability(systemInfoAdapter));
        var draft = new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft(
                    "read",
                    "system.info.read",
                    Parameters: Parameters(("includeArchitecture", PlanParameterValue.FromBoolean(true))))
            ]
        };
        var validation = context.Pipeline.Validate(draft);
        Assert.True(validation.IsValid, DescribeIssues(validation));
        var plan = Assert.IsType<ValidatedPlan>(validation.Plan);

        var denied = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Denied, denied.Status);
        Assert.Empty(denied.Steps);
        Assert.False(denied.Authorization?.IsAllowed);
        Assert.Contains("system.info.read", denied.Authorization?.MissingPermissions ?? []);
        Assert.Equal(0, systemInfoAdapter.Calls);

        var grant = await context.Permissions.GrantAsync("local-user", "system.info.read");
        Assert.True(grant.Succeeded, grant.Message);

        var allowed = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Succeeded, allowed.Status);
        var step = Assert.Single(allowed.Steps);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, step.Status);
        Assert.Equal(PlanStepVerificationStatus.Verified, step.Verification.Status);
        Assert.Equal("10.0.26300", step.Outputs["osVersion"].StringValue);
        Assert.Equal("Windows", step.Outputs["platform"].StringValue);
        Assert.Equal("x64", step.Outputs["architecture"].StringValue);
        Assert.Equal(1, systemInfoAdapter.Calls);
        Assert.True(allowed.IsRetrySafe);
    }

    [Fact]
    public async Task Live_permission_revocation_denies_before_implementation_lookup()
    {
        var systemInfoAdapter = FakeSystemInfoAdapter.Success();
        var context = CreateContext(new SystemInfoCapability(systemInfoAdapter));
        var plan = ValidPlan(context.Pipeline, new PlanStepDraft("read", "system.info.read"));
        Assert.True((await context.Permissions.GrantAsync("local-user", "system.info.read")).Succeeded);
        Assert.True((await context.Permissions.RevokeAsync("local-user", "system.info.read")).Succeeded);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Denied, result.Status);
        Assert.Empty(result.Steps);
        Assert.Equal(0, systemInfoAdapter.Calls);
    }

    [Fact]
    public async Task ApplicationLaunch_plan_requires_exact_plan_confirmation_and_routes_once()
    {
        var resolver = FakeApplicationResolver.Fixed();
        var adapter = FakeApplicationLifecycleAdapter.Success();
        var context = CreateContext(new ApplicationLaunchCapability(resolver, adapter));
        var draft = new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft(
                    "launch",
                    "application.launch",
                    Parameters: Parameters(("application", PlanParameterValue.FromString("notepad"))))
            ]
        };
        var validation = context.Pipeline.Validate(draft);
        Assert.True(validation.IsValid, DescribeIssues(validation));
        var plan = Assert.IsType<ValidatedPlan>(validation.Plan);
        Assert.True((await context.Permissions.GrantAsync("local-user", "application.launch")).Succeeded);

        var withoutConfirmation = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Denied, withoutConfirmation.Status);
        Assert.Empty(withoutConfirmation.Steps);
        Assert.Equal(0, adapter.Calls);

        var preview = context.Confirmations.CreatePreview(plan, "local-user");
        var issued = await context.Confirmations.IssueAsync(plan, preview);
        Assert.True(issued.Succeeded, issued.Message);
        var token = Assert.IsType<ConfirmationGrant>(issued.Grant).Token;

        var allowed = await context.Pipeline.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", ConfirmationToken: token));
        Assert.Equal(PlanExecutionStatus.Succeeded, allowed.Status);
        var step = Assert.Single(allowed.Steps);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, step.Status);
        Assert.Equal(1, adapter.Calls);
        Assert.Equal("notepad", adapter.Requests[0].ApplicationId);
        Assert.Equal(@"C:\Windows\System32\notepad.exe", adapter.Requests[0].ExecutablePath);
        Assert.True(step.Outputs["launched"].BooleanValue);
        Assert.Equal("notepad", step.Outputs["application"].StringValue);
        Assert.False(allowed.IsRetrySafe);

        var replay = await context.Pipeline.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", ConfirmationToken: token));
        Assert.Equal(PlanExecutionStatus.Denied, replay.Status);
        Assert.Equal(1, adapter.Calls);
    }

    [Fact]
    public async Task Unbound_built_in_capability_fails_closed_at_implementation_gate()
    {
        var context = CreateContext(new SystemInfoCapability(FakeSystemInfoAdapter.Success()));
        var draft = new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft(
                    "search",
                    "file.search",
                    Parameters: Parameters(("file", PlanParameterValue.FromString("nova.txt"))))
            ]
        };
        var validation = context.Pipeline.Validate(draft);
        Assert.True(validation.IsValid, DescribeIssues(validation));
        var plan = Assert.IsType<ValidatedPlan>(validation.Plan);
        Assert.True((await context.Permissions.GrantAsync("local-user", "filesystem.read")).Succeeded);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Failed, result.Status);
        Assert.Equal("implementation_unavailable", result.ErrorCode);
        Assert.Empty(result.Steps);
    }

    [Fact]
    public async Task Unsupported_host_fails_step_with_safe_error_contract()
    {
        var unsupported = new FakeSystemInfoAdapter((_, _) => Task.FromResult(new SystemInfoResult
        {
            Outcome = WindowsAdapterOutcome.Unsupported(
                WindowsAdapterErrorCodes.UnsupportedPlatform,
                "The host is not Windows.")
        }));
        var context = CreateContext(new SystemInfoCapability(unsupported));
        var plan = ValidPlan(context.Pipeline, new PlanStepDraft("read", "system.info.read"));
        Assert.True((await context.Permissions.GrantAsync("local-user", "system.info.read")).Succeeded);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Failed, result.Status);
        var step = Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.Failed, step.Status);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, step.ErrorCode);
        Assert.Equal(PlanStepVerificationStatus.NotRun, step.Verification.Status);
        Assert.Empty(step.Outputs);
    }

    [Fact]
    public async Task Cancellation_during_idempotent_system_info_step_marks_plan_cancelled()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new FakeSystemInfoAdapter(async (_, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new SystemInfoResult { Outcome = WindowsAdapterOutcome.Cancelled() };
        });
        var context = CreateContext(new SystemInfoCapability(adapter));
        var plan = ValidPlan(context.Pipeline, new PlanStepDraft("read", "system.info.read"));
        Assert.True((await context.Permissions.GrantAsync("local-user", "system.info.read")).Succeeded);
        using var cancellation = new CancellationTokenSource();

        var execution = context.Pipeline.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user"),
            cancellationToken: cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        var result = await execution;

        Assert.Equal(PlanExecutionStatus.Cancelled, result.Status);
        var step = Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.Cancelled, step.Status);
        Assert.Equal("cancelled", step.ErrorCode);
        Assert.Empty(step.Outputs);
    }

    [Fact]
    public async Task Cancellation_during_non_idempotent_launch_marks_plan_outcome_unknown()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new FakeApplicationLifecycleAdapter(async (request, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new ApplicationLaunchResult
            {
                Outcome = WindowsAdapterOutcome.Cancelled(),
                ApplicationId = request.ApplicationId
            };
        });
        var context = CreateContext(new ApplicationLaunchCapability(FakeApplicationResolver.Fixed(), adapter));
        var draft = new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft(
                    "launch",
                    "application.launch",
                    Parameters: Parameters(("application", PlanParameterValue.FromString("notepad"))))
            ]
        };
        var validation = context.Pipeline.Validate(draft);
        Assert.True(validation.IsValid, DescribeIssues(validation));
        var plan = Assert.IsType<ValidatedPlan>(validation.Plan);
        Assert.True((await context.Permissions.GrantAsync("local-user", "application.launch")).Succeeded);
        var preview = context.Confirmations.CreatePreview(plan, "local-user");
        var issued = await context.Confirmations.IssueAsync(plan, preview);
        Assert.True(issued.Succeeded, issued.Message);
        var token = Assert.IsType<ConfirmationGrant>(issued.Grant).Token;
        using var cancellation = new CancellationTokenSource();

        var execution = context.Pipeline.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", ConfirmationToken: token),
            cancellationToken: cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        var result = await execution;

        Assert.Equal(PlanExecutionStatus.OutcomeUnknown, result.Status);
        var step = Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.OutcomeUnknown, step.Status);
        Assert.Equal("step_cancelled_outcome_unknown", step.ErrorCode);
        Assert.False(result.IsRetrySafe);
        Assert.Equal(1, adapter.Calls);
    }

    private static TestContext CreateContext(params ICapabilityImplementation[] implementations)
    {
        var registry = new CapabilityRegistry(
            Path.Combine(Path.GetTempPath(), "NOVA.Windows.Tests", Guid.NewGuid().ToString("N")),
            environment: WindowsEnvironment);
        var store = new InMemoryPermissionStore();
        var permissions = new PermissionService(registry, store);
        var confirmations = new ConfirmationService();
        var authorizer = new PlanAuthorizer(permissions, confirmations);
        var lookup = new CapabilityImplementationRegistry();
        foreach (var implementation in implementations)
        {
            lookup.Register(implementation);
        }

        var pipeline = new PlanPipelineService(
            registry,
            authorizer,
            lookup);
        return new TestContext(registry, permissions, confirmations, lookup, pipeline);
    }

    private static ValidatedPlan ValidPlan(PlanPipelineService pipeline, params PlanStepDraft[] steps)
    {
        var validation = pipeline.Validate(new PlanDraft { Steps = steps });
        Assert.True(validation.IsValid, DescribeIssues(validation));
        return Assert.IsType<ValidatedPlan>(validation.Plan);
    }

    private static string DescribeIssues(PlanValidationResult result) =>
        string.Join(", ", result.Issues.Select(issue => $"{issue.Code}:{issue.Message}"));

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

    private sealed record TestContext(
        CapabilityRegistry Registry,
        PermissionService Permissions,
        ConfirmationService Confirmations,
        CapabilityImplementationRegistry Implementations,
        PlanPipelineService Pipeline);
}
