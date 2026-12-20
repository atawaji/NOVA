using System.Text.Json;
using CIE.Core.Samples;
using NOVA.Contracts.Language;
using NOVA.Language;
using Xunit;

namespace NOVA.Spike.CapabilityBoundary.Tests;

public sealed class SpikeDBoundaryTests
{
    private static readonly AuthorizationContext FullContext = new(
        "test-user",
        new HashSet<string>(StringComparer.Ordinal) { "system.info.read", "mock.notes.write" });

    private static readonly AuthorizationContext ReadOnlyContext = new(
        "limited-user",
        new HashSet<string>(StringComparer.Ordinal) { "system.info.read" });

    private static (CapabilityBoundary Boundary, MockNoteStore Store, CapabilityRegistry Registry) CreateBoundary(
        TimeSpan? writeDelay = null,
        bool includeWrite = true)
    {
        var store = new MockNoteStore();
        var registry = new CapabilityRegistry();
        registry.Register(new OsInfoCapability());
        if (includeWrite)
        {
            registry.Register(new MockNoteCapability(store, writeDelay));
        }
        return (new CapabilityBoundary(registry), store, registry);
    }

    private static ProposedPlan ReadProposal() => new(new[]
    {
        new ProposedStep("system.info.read", new Dictionary<string, object?> { ["includeArchitecture"] = true }),
    });

    private static ProposedPlan WriteProposal(string text = "NOVA mock note") => new(new[]
    {
        new ProposedStep("mock.note.write", new Dictionary<string, object?> { ["text"] = text }),
    });

    private static ValidatedPlan ValidatePlan(CapabilityBoundary boundary, ProposedPlan proposal, string correlationId = "validate")
    {
        var result = boundary.Validate(proposal, correlationId, FullContext.PrincipalId);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return Assert.IsType<ValidatedPlan>(result.Plan);
    }

    [Fact]
    public async Task ReadOnlyCapability_ValidatesAuthorizesAndExecutesWithoutConfirmation()
    {
        var (boundary, _, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, ReadProposal());

        var authorization = boundary.Authorize(plan, FullContext, "read");
        var result = await boundary.ExecuteAsync(plan, FullContext, confirmationId: null, "read");

        Assert.True(authorization.Allowed);
        Assert.False(plan.RequiresConfirmation);
        Assert.Equal(BoundaryStatus.Succeeded, result.Status);
        var output = Assert.Single(result.Outputs);
        Assert.Equal("system.info.read", output.CapabilityId);
        Assert.Equal("read-only", output.Data["capability"]);
        Assert.True(output.Data.ContainsKey("architecture"));
    }

    [Fact]
    public async Task WriteCapability_WithoutConfirmation_IsDeniedAndDoesNotMutateStore()
    {
        var (boundary, store, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal());

        var result = await boundary.ExecuteAsync(plan, FullContext, confirmationId: null, "unconfirmed");

        Assert.Equal(BoundaryStatus.Denied, result.Status);
        Assert.Equal("confirmation_required", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task ExactPlanConfirmation_ExecutesOnceAndReplayIsDenied()
    {
        var (boundary, store, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal());
        var confirmation = boundary.IssueConfirmation(plan, FullContext.PrincipalId, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "issue");

        var first = await boundary.ExecuteAsync(plan, FullContext, confirmation.ConfirmationId, "first");
        var replay = await boundary.ExecuteAsync(plan, FullContext, confirmation.ConfirmationId, "replay");

        Assert.Equal(BoundaryStatus.Succeeded, first.Status);
        Assert.Equal(BoundaryStatus.Denied, replay.Status);
        Assert.Equal("confirmation_already_used", replay.ErrorCode);
        Assert.Equal(new[] { "NOVA mock note" }, store.Notes);
    }

    [Fact]
    public async Task ConfirmationForOriginalPlan_IsRejectedAfterParameterChange()
    {
        var (boundary, store, _) = CreateBoundary();
        var original = ValidatePlan(boundary, WriteProposal("NOVA mock note"));
        var confirmation = boundary.IssueConfirmation(original, FullContext.PrincipalId, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "issue");
        var changed = ValidatePlan(boundary, WriteProposal("NOVA changed note"), "changed");

        var result = await boundary.ExecuteAsync(changed, FullContext, confirmation.ConfirmationId, "changed-execute");

        Assert.NotEqual(original.PlanHash, changed.PlanHash);
        Assert.Equal(BoundaryStatus.Denied, result.Status);
        Assert.Equal("confirmation_plan_mismatch", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task Confirmation_IssuedToAnotherPrincipal_IsRejected()
    {
        var (boundary, store, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal());
        var confirmation = boundary.IssueConfirmation(plan, "other-user", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "issue");

        var result = await boundary.ExecuteAsync(plan, FullContext, confirmation.ConfirmationId, "wrong-principal");

        Assert.Equal(BoundaryStatus.Denied, result.Status);
        Assert.Equal("confirmation_principal_mismatch", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task ExpiredConfirmation_IsRejected()
    {
        var (boundary, store, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal());
        var confirmation = boundary.IssueConfirmation(plan, FullContext.PrincipalId, DateTimeOffset.UtcNow.AddMinutes(-10), TimeSpan.FromMinutes(1), "issue");

        var result = await boundary.ExecuteAsync(plan, FullContext, confirmation.ConfirmationId, "expired");

        Assert.Equal(BoundaryStatus.Denied, result.Status);
        Assert.Equal("confirmation_expired", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task MissingPermission_IsDeniedAndExecutionRechecksAuthorization()
    {
        var (boundary, store, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal());

        var authorization = boundary.Authorize(plan, ReadOnlyContext, "auth");
        var result = await boundary.ExecuteAsync(plan, ReadOnlyContext, confirmationId: "ignored", "execute");

        Assert.False(authorization.Allowed);
        Assert.Equal(new[] { "mock.notes.write" }, authorization.MissingPermissions);
        Assert.Equal(BoundaryStatus.Denied, result.Status);
        Assert.Equal("authorization_denied", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task AnonymousPrincipal_IsDenied()
    {
        var (boundary, store, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal());
        var anonymous = new AuthorizationContext(" ", new HashSet<string>(StringComparer.Ordinal) { "mock.notes.write" });

        var result = await boundary.ExecuteAsync(plan, anonymous, confirmationId: null, "anonymous");

        Assert.Equal(BoundaryStatus.Denied, result.Status);
        Assert.Equal("authorization_denied", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task CancellationBeforeSlowMockCommit_ReturnsCancelledAndLeavesStoreUnchanged()
    {
        var (boundary, store, _) = CreateBoundary(TimeSpan.FromSeconds(5));
        var plan = ValidatePlan(boundary, WriteProposal("NOVA cancelled note"));
        var confirmation = boundary.IssueConfirmation(plan, FullContext.PrincipalId, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "issue");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var result = await boundary.ExecuteAsync(plan, FullContext, confirmation.ConfirmationId, "cancel", cts.Token);

        Assert.Equal(BoundaryStatus.Cancelled, result.Status);
        Assert.Equal("cancelled", result.ErrorCode);
        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task ThrowingCapability_ReturnsRedactedFailureAndRecordsAudit()
    {
        var (boundary, _, _) = CreateBoundary();
        var registry = new CapabilityRegistry();
        registry.Register(new ThrowingCapability("secret-value-that-must-not-leak"));
        var failingBoundary = new CapabilityBoundary(registry);
        var plan = ValidatePlan(failingBoundary, new ProposedPlan(new[]
        {
            new ProposedStep("test.throw", new Dictionary<string, object?> { ["text"] = "hello" }),
        }), "failure");

        var result = await failingBoundary.ExecuteAsync(plan, FullContext, confirmationId: null, "failure");

        Assert.Equal(BoundaryStatus.Failed, result.Status);
        Assert.Equal("execution_failed", result.ErrorCode);
        Assert.DoesNotContain("secret-value-that-must-not-leak", result.SafeMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-value-that-must-not-leak", JsonSerializer.Serialize(failingBoundary.Audit.Events), StringComparison.Ordinal);
        Assert.Contains(failingBoundary.Audit.Events, e => e.Action == "capability.execution" && e.Outcome == "failed" && e.ReasonCode == "capability_error");
    }

    [Fact]
    public void Validation_RejectsUnknownDisabledEmptyOversizedAndMalformedPlans()
    {
        var (boundary, _, registry) = CreateBoundary();
        registry.Disable("mock.note.write");

        var unknown = boundary.Validate(
            new ProposedPlan(new[] { new ProposedStep("application.launch", new Dictionary<string, object?> { ["application"] = "notepad" }) }),
            "unknown",
            FullContext.PrincipalId);
        var disabled = boundary.Validate(WriteProposal(), "disabled", FullContext.PrincipalId);
        var empty = boundary.Validate(new ProposedPlan(Array.Empty<ProposedStep>()), "empty", FullContext.PrincipalId);
        var tooMany = boundary.Validate(
            new ProposedPlan(Enumerable.Range(0, 17).Select(_ => new ProposedStep("system.info.read", new Dictionary<string, object?>())).ToArray()),
            "too-many",
            FullContext.PrincipalId);
        var missing = boundary.Validate(
            new ProposedPlan(new[] { new ProposedStep("system.info.read", new Dictionary<string, object?> { ["unknown"] = true }) }),
            "missing",
            FullContext.PrincipalId);

        Assert.False(unknown.Success);
        Assert.Contains(unknown.Errors, e => e.EndsWith("unknown_capability", StringComparison.Ordinal));
        Assert.DoesNotContain(unknown.Errors, e => e.Contains("notepad", StringComparison.Ordinal));
        Assert.False(disabled.Success);
        Assert.Contains(disabled.Errors, e => e.EndsWith("capability_disabled", StringComparison.Ordinal));
        Assert.False(empty.Success);
        Assert.Contains("empty_plan", empty.Errors);
        Assert.False(tooMany.Success);
        Assert.Contains("plan_too_large", tooMany.Errors);
        Assert.False(missing.Success);
        Assert.Contains(missing.Errors, e => e.EndsWith("parameter_not_allowed:unknown", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Validation_EnforcesDeclaredStringLengthAndPresence(int length)
    {
        var (boundary, _, _) = CreateBoundary();
        var text = new string('x', length);

        var oversizedOrEmpty = boundary.Validate(WriteProposal(text), "length", FullContext.PrincipalId);
        var wrongType = boundary.Validate(
            new ProposedPlan(new[] { new ProposedStep("mock.note.write", new Dictionary<string, object?> { ["text"] = 42 }) }),
            "type",
            FullContext.PrincipalId);

        Assert.False(oversizedOrEmpty.Success);
        Assert.Contains(oversizedOrEmpty.Errors, e => e.EndsWith("parameter_out_of_range:text", StringComparison.Ordinal));
        Assert.False(wrongType.Success);
        Assert.Contains(wrongType.Errors, e => e.EndsWith("parameter_type_invalid:text", StringComparison.Ordinal));
    }

    [Fact]
    public void CieProposal_IsConvertedAndRejectedBecauseApplicationLaunchIsNotRegistered()
    {
        var service = new CieLanguageService(DemoDomain.Create());
        var session = service.CreateSession();
        var envelope = service.Interpret(session, "open notepad");
        var languageProposal = Assert.IsType<PlanProposal>(envelope.ProposedPlan);
        var converted = ProposedPlan.FromLanguageProposal(languageProposal);
        var (boundary, store, _) = CreateBoundary();

        var validation = boundary.Validate(converted, "cie", FullContext.PrincipalId);

        Assert.Equal("application.launch", Assert.Single(converted.Steps).CapabilityId);
        Assert.False(validation.Success);
        Assert.Contains(validation.Errors, e => e.EndsWith("unknown_capability", StringComparison.Ordinal));
        Assert.Empty(store.Notes);
    }

    [Fact]
    public void PlanHash_IsOrderIndependentAndTypeSensitive()
    {
        var descriptor = new CapabilityDescriptor(
            "test.echo",
            "1.0.0",
            RiskLevel.ReadOnly,
            Array.Empty<string>(),
            RequiresConfirmation: false,
            IsIdempotent: true,
            new[]
            {
                new CapabilityParameter("a", CapabilityParameterType.String, true),
                new CapabilityParameter("b", CapabilityParameterType.String, false),
                new CapabilityParameter("flag", CapabilityParameterType.Boolean, false),
            });

        ValidatedStep Step(params (string Key, object? Value)[] values) =>
            new(0, descriptor, values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal));

        var first = PlanHasher.Compute(new[] { Step(("a", "x;b=y"), ("b", "z"), ("flag", true)) });
        var reordered = PlanHasher.Compute(new[] { Step(("flag", true), ("b", "z"), ("a", "x;b=y")) });
        var delimiterShifted = PlanHasher.Compute(new[] { Step(("a", "x"), ("b", "y"), ("flag", true)) });
        var textFlag = PlanHasher.Compute(new[] { Step(("a", "x;b=y"), ("b", "z"), ("flag", "true")) });

        Assert.Equal(first, reordered);
        Assert.NotEqual(first, delimiterShifted);
        Assert.NotEqual(first, textFlag);
        Assert.Equal(64, first.Length);
    }

    [Fact]
    public async Task AuditLog_RecordsLifecycleWithoutParameterContent()
    {
        var (boundary, _, _) = CreateBoundary();
        var plan = ValidatePlan(boundary, WriteProposal("private note content"));
        var confirmation = boundary.IssueConfirmation(plan, FullContext.PrincipalId, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "issue");
        await boundary.ExecuteAsync(plan, FullContext, confirmation.ConfirmationId, "execute");

        var serialized = JsonSerializer.Serialize(boundary.Audit.Events);

        Assert.Contains(boundary.Audit.Events, e => e.Action == "plan.validation" && e.Outcome == "accepted");
        Assert.Contains(boundary.Audit.Events, e => e.Action == "plan.authorization" && e.Outcome == "granted");
        Assert.Contains(boundary.Audit.Events, e => e.Action == "confirmation.issued" && e.Outcome == "accepted");
        Assert.Contains(boundary.Audit.Events, e => e.Action == "confirmation.validation" && e.Outcome == "accepted");
        Assert.Contains(boundary.Audit.Events, e => e.Action == "capability.execution" && e.Outcome == "succeeded");
        Assert.Contains(boundary.Audit.Events, e => e.Action == "execution" && e.Outcome == "succeeded");
        Assert.DoesNotContain("private note content", serialized, StringComparison.Ordinal);
        Assert.All(boundary.Audit.Events, e => Assert.False(string.IsNullOrWhiteSpace(e.CorrelationId)));
    }

    [Fact]
    public async Task CapabilityDefinitionChangedAfterValidation_IsRejectedAtExecution()
    {
        var registryA = new CapabilityRegistry();
        registryA.Register(new DefinitionCapability(requiresConfirmation: false));
        var validationBoundary = new CapabilityBoundary(registryA);
        var validated = ValidatePlan(validationBoundary, new ProposedPlan(new[]
        {
            new ProposedStep("test.definition", new Dictionary<string, object?> { ["text"] = "value" }),
        }));

        var registryB = new CapabilityRegistry();
        registryB.Register(new DefinitionCapability(requiresConfirmation: true));
        var executionBoundary = new CapabilityBoundary(registryB);

        var result = await executionBoundary.ExecuteAsync(validated, FullContext, confirmationId: null, "definition-change");

        Assert.Equal(BoundaryStatus.Rejected, result.Status);
        Assert.Equal("capability_definition_changed", result.ErrorCode);
        Assert.Contains(executionBoundary.Audit.Events, e => e.ReasonCode == "capability_definition_changed");
    }

    private sealed class ThrowingCapability : ICapabilityHandler
    {
        private readonly string _secret;

        public ThrowingCapability(string secret)
        {
            _secret = secret;
        }

        public CapabilityDescriptor Descriptor { get; } = new(
            "test.throw",
            "1.0.0",
            RiskLevel.ReadOnly,
            Array.Empty<string>(),
            RequiresConfirmation: false,
            IsIdempotent: false,
            new[] { new CapabilityParameter("text", CapabilityParameterType.String, true) });

        public Task<IReadOnlyDictionary<string, object?>> ExecuteAsync(
            IReadOnlyDictionary<string, object?> parameters,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"handler failed with {_secret}");
    }

    private sealed class DefinitionCapability : ICapabilityHandler
    {
        public DefinitionCapability(bool requiresConfirmation)
        {
            Descriptor = new CapabilityDescriptor(
                "test.definition",
                "1.0.0",
                RiskLevel.ReadOnly,
                Array.Empty<string>(),
                requiresConfirmation,
                IsIdempotent: true,
                new[] { new CapabilityParameter("text", CapabilityParameterType.String, true) });
        }

        public CapabilityDescriptor Descriptor { get; }

        public Task<IReadOnlyDictionary<string, object?>> ExecuteAsync(
            IReadOnlyDictionary<string, object?> parameters,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?> { ["ok"] = true });
    }
}
