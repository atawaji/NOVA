using System.Text.RegularExpressions;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Automation;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Core.Authorization;
using NOVA.Core.Capabilities;
using NOVA.Core.Execution;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellProbeEchoPipelineTests
{
    private static readonly CapabilityRuntimeEnvironment WindowsEnvironment = new(
        CapabilityPlatform.Windows,
        new Version(10, 0, 26300),
        CapabilityArchitecture.X64);

    private static readonly Regex SafeCorrelationPattern = new(
        "^[A-Za-z0-9._:-]{1,64}$",
        RegexOptions.CultureInvariant);

    [Fact]
    public async Task Host_probe_plan_is_denied_by_default_and_runs_only_after_grant()
    {
        var host = new FakePowerShellHost();
        var bridge = new PowerShellProbeEchoCapability(host);
        var context = CreateContext(bridge);
        var plan = ValidPlan(context.Pipeline, "  NOVA host  ", repeat: 2);

        var denied = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Denied, denied.Status);
        Assert.Empty(denied.Steps);
        Assert.False(denied.Authorization?.IsAllowed);
        Assert.Contains("host.probe.invoke", denied.Authorization?.MissingPermissions ?? []);
        Assert.Equal(0, host.Calls);

        var grant = await context.Permissions.GrantAsync("local-user", "host.probe.invoke");
        Assert.True(grant.Succeeded, grant.Message);

        var allowed = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Succeeded, allowed.Status);
        Assert.True(allowed.IsRetrySafe);
        var step = Assert.Single(allowed.Steps);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, step.Status);
        Assert.Equal(PlanStepVerificationStatus.Verified, step.Verification.Status);
        Assert.Equal(1, step.Outputs["schemaVersion"].IntegerValue);
        Assert.Equal("NOVA host", step.Outputs["text"].StringValue);
        Assert.Equal(2, step.Outputs["repeat"].IntegerValue);
        Assert.Equal(18, step.Outputs["length"].IntegerValue);
        Assert.Equal(4, step.Outputs.Count);

        var invocation = Assert.Single(host.Requests);
        Assert.Equal(PowerShellHostAssets.PackagedProbeModuleId, invocation.ModuleId);
        Assert.Equal("Get-NovaHostProbeEcho", invocation.FunctionId);
        Assert.Null(invocation.TimeoutMilliseconds);
        Assert.NotNull(invocation.CorrelationId);
        Assert.Matches(SafeCorrelationPattern, invocation.CorrelationId);
        Assert.Equal("  NOVA host  ", invocation.Parameters["Text"].StringValue);
        Assert.Equal(2, invocation.Parameters["Repeat"].IntegerValue);

        var revoke = await context.Permissions.RevokeAsync("local-user", "host.probe.invoke");
        Assert.True(revoke.Succeeded, revoke.Message);
        var revoked = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Denied, revoked.Status);
        Assert.Empty(revoked.Steps);
        Assert.Equal(1, host.Calls);
    }

    [Fact]
    public async Task Granted_plan_without_bound_implementation_fails_closed_before_steps()
    {
        var context = CreateContext();
        var plan = ValidPlan(context.Pipeline, "unbound");
        var grant = await context.Permissions.GrantAsync("local-user", "host.probe.invoke");
        Assert.True(grant.Succeeded, grant.Message);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Failed, result.Status);
        Assert.Equal("implementation_unavailable", result.ErrorCode);
        Assert.Empty(result.Steps);
    }

    [Fact]
    public async Task Invalid_host_output_fails_step_without_verifying_or_leaking_output()
    {
        var host = new FakePowerShellHost((request, _) => Task.FromResult(
            PowerShellProbeTestData.Success(
                request,
                useExplicitData: true,
                data: PowerShellProbeTestData.EchoData("tampered", 1))));
        var bridge = new PowerShellProbeEchoCapability(host);
        var context = CreateContext(bridge);
        var plan = ValidPlan(context.Pipeline, "expected");
        Assert.True((await context.Permissions.GrantAsync("local-user", "host.probe.invoke")).Succeeded);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Failed, result.Status);
        var step = Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.Failed, step.Status);
        Assert.Equal("powershell_host_result_invalid", step.ErrorCode);
        Assert.Equal(PlanStepVerificationStatus.NotRun, step.Verification.Status);
        Assert.Empty(step.Outputs);
        Assert.DoesNotContain("tampered", step.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, host.Calls);
    }

    [Fact]
    public async Task Host_failures_and_exceptions_map_to_safe_pipeline_outcomes()
    {
        var uncertainHost = new FakePowerShellHost((request, _) => Task.FromResult(
            PowerShellProbeTestData.Failure(
                request,
                PowerShellInvocationStatus.Failed,
                outcomeUncertain: true,
                errorCode: "worker_crashed",
                safeMessage: "The worker stopped unexpectedly.")));
        var uncertainContext = CreateContext(new PowerShellProbeEchoCapability(uncertainHost));
        var uncertainPlan = ValidPlan(uncertainContext.Pipeline, "uncertain");
        Assert.True((await uncertainContext.Permissions.GrantAsync("local-user", "host.probe.invoke")).Succeeded);

        var uncertain = await uncertainContext.Pipeline.ExecuteAsync(
            new PlanExecutionRequest(uncertainPlan, "local-user"));
        Assert.Equal(PlanExecutionStatus.OutcomeUnknown, uncertain.Status);
        var uncertainStep = Assert.Single(uncertain.Steps);
        Assert.Equal(PlanStepExecutionStatus.OutcomeUnknown, uncertainStep.Status);
        Assert.Equal("worker_crashed", uncertainStep.ErrorCode);
        Assert.Empty(uncertainStep.Outputs);
        Assert.Equal(PlanStepVerificationStatus.NotRun, uncertainStep.Verification.Status);

        var throwingHost = new FakePowerShellHost((_, _) =>
            throw new InvalidOperationException("raw secret exception detail"));
        var throwingContext = CreateContext(new PowerShellProbeEchoCapability(throwingHost));
        var throwingPlan = ValidPlan(throwingContext.Pipeline, "throwing");
        Assert.True((await throwingContext.Permissions.GrantAsync("local-user", "host.probe.invoke")).Succeeded);

        var failed = await throwingContext.Pipeline.ExecuteAsync(
            new PlanExecutionRequest(throwingPlan, "local-user"));
        Assert.Equal(PlanExecutionStatus.Failed, failed.Status);
        var failedStep = Assert.Single(failed.Steps);
        Assert.Equal(PlanStepExecutionStatus.Failed, failedStep.Status);
        Assert.Equal("powershell_host_failed", failedStep.ErrorCode);
        Assert.Empty(failedStep.Outputs);
        Assert.DoesNotContain("raw secret", failedStep.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancelling_during_idempotent_probe_invocation_marks_plan_cancelled()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakePowerShellHost(async (request, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return PowerShellProbeTestData.Success(request);
        });
        var context = CreateContext(new PowerShellProbeEchoCapability(host));
        var plan = ValidPlan(context.Pipeline, "cancel");
        Assert.True((await context.Permissions.GrantAsync("local-user", "host.probe.invoke")).Succeeded);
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
        Assert.Equal(1, host.Calls);
        Assert.True(host.Tokens[0].IsCancellationRequested);
    }

    [Fact]
    public async Task Missing_powershell_runtime_is_lazy_and_maps_to_safe_unavailable_failure()
    {
        var factoryCalls = 0;
        var bridge = new PowerShellProbeEchoCapability(() =>
        {
            factoryCalls++;
            throw new PowerShellHostConfigurationException(@"raw missing runtime path C:\secret\pwsh.exe");
        });
        var context = CreateContext(bridge);
        var plan = ValidPlan(context.Pipeline, "unavailable");
        Assert.Equal(0, factoryCalls);

        var grant = await context.Permissions.GrantAsync("local-user", "host.probe.invoke");
        Assert.True(grant.Succeeded, grant.Message);
        Assert.Equal(0, factoryCalls);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Failed, result.Status);
        var step = Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.Failed, step.Status);
        Assert.Equal("powershell_host_unavailable", step.ErrorCode);
        Assert.Equal("The PowerShell automation host is not available.", step.Message);
        Assert.Empty(step.Outputs);
        Assert.Equal(1, factoryCalls);
    }

    [Fact]
    public async Task Live_packaged_probe_runs_end_to_end_and_verifies_declared_outputs()
    {
        await using var environment = PowerShellTestEnvironment.Create();
        await using var host = environment.CreateProbeHost();
        var context = CreateContext(new PowerShellProbeEchoCapability(host));
        var plan = ValidPlan(context.Pipeline, "  NOVA live  ", repeat: 3);
        Assert.True((await context.Permissions.GrantAsync("local-user", "host.probe.invoke")).Succeeded);

        var result = await context.Pipeline.ExecuteAsync(new PlanExecutionRequest(plan, "local-user"));

        Assert.Equal(PlanExecutionStatus.Succeeded, result.Status);
        Assert.True(result.IsRetrySafe);
        var step = Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, step.Status);
        Assert.Equal(PlanStepVerificationStatus.Verified, step.Verification.Status);
        Assert.Equal(1, step.Outputs["schemaVersion"].IntegerValue);
        Assert.Equal("NOVA live", step.Outputs["text"].StringValue);
        Assert.Equal(3, step.Outputs["repeat"].IntegerValue);
        Assert.Equal(27, step.Outputs["length"].IntegerValue);
    }

    private static PipelineContext CreateContext(ICapabilityImplementation? implementation = null)
    {
        var registry = new CapabilityRegistry(
            Path.Combine(Path.GetTempPath(), "NOVA.PowerShell.Tests", Guid.NewGuid().ToString("N")),
            environment: WindowsEnvironment);
        var store = new InMemoryProbePermissionStore();
        var permissions = new PermissionService(registry, store);
        var confirmations = new ConfirmationService();
        var authorizer = new PlanAuthorizer(permissions, confirmations);
        var lookup = new CapabilityImplementationRegistry();
        if (implementation is not null)
        {
            lookup.Register(implementation);
        }

        var pipeline = new PlanPipelineService(registry, authorizer, lookup);
        return new PipelineContext(registry, permissions, lookup, pipeline);
    }

    private static ValidatedPlan ValidPlan(PlanPipelineService pipeline, string text, int? repeat = null)
    {
        var parameters = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal)
        {
            ["text"] = PlanParameterValue.FromString(text)
        };
        if (repeat is not null)
        {
            parameters["repeat"] = PlanParameterValue.FromInteger(repeat.Value);
        }

        var validation = pipeline.Validate(new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft("probe", "host.probe.echo", Parameters: parameters)
            ]
        });
        Assert.True(validation.IsValid, string.Join(", ", validation.Issues.Select(issue => $"{issue.Code}:{issue.Message}")));
        return Assert.IsType<ValidatedPlan>(validation.Plan);
    }

    private sealed record PipelineContext(
        CapabilityRegistry Registry,
        PermissionService Permissions,
        CapabilityImplementationRegistry Implementations,
        PlanPipelineService Pipeline);
}

internal sealed class InMemoryProbePermissionStore : IPermissionStore
{
    private readonly List<PermissionGrantRecord> _grants = [];

    public Task<PermissionSnapshot> LoadAsync(
        string principalId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var grants = _grants
            .Where(grant => string.Equals(grant.PrincipalId, principalId, StringComparison.Ordinal))
            .OrderBy(grant => grant.Permission, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult(new PermissionSnapshot(
            AuthorizationContract.CurrentSchemaVersion,
            principalId,
            grants,
            LoadSucceeded: true,
            "Permission grants loaded."));
    }

    public Task<PermissionMutationResult> GrantAsync(
        PermissionGrantRecord grant,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _grants.Add(grant);
        return Task.FromResult(PermissionMutationResult.Success(
            "permission_granted",
            "Permission granted.",
            grant));
    }

    public Task<PermissionMutationResult> RevokeAsync(
        string principalId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var removed = _grants.RemoveAll(grant =>
            string.Equals(grant.PrincipalId, principalId, StringComparison.Ordinal)
            && string.Equals(grant.Permission, permission, StringComparison.Ordinal)) > 0;
        return Task.FromResult(removed
            ? PermissionMutationResult.Success("permission_revoked", "Permission revoked.")
            : PermissionMutationResult.Failure("permission_not_found", "Permission was not granted."));
    }
}
