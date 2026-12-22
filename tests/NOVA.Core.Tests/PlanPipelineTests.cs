using NOVA.Contracts.Activity;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Conversation;
using NOVA.Contracts.Execution;
using NOVA.Contracts.Language;
using NOVA.Core.Activity;
using NOVA.Core.Capabilities;
using NOVA.Core.Execution;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class PlanPipelineTests
{
    private static readonly CapabilityRuntimeEnvironment WindowsEnvironment = new(
        CapabilityPlatform.Windows,
        new Version(10, 0, 26300),
        CapabilityArchitecture.X64);

    [Fact]
    public void PreflightResolvesDependenciesIntoStableOrderAndAggregatesMetadata()
    {
        var registry = CreateRegistry(ReadDescriptor(), NotifyDescriptor(), AuditDescriptor());
        var draft = new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft(
                    "notify",
                    "test.notify",
                    Parameters: Parameters(("message", PlanParameterValue.FromString("hello"))),
                    DependsOn: ["read"]),
                new PlanStepDraft(
                    "read",
                    "test.read",
                    Parameters: Parameters(("q", PlanParameterValue.FromString("hello")))),
                new PlanStepDraft("audit", "test.audit")
            ]
        };

        var result = new PlanPreflightValidator(registry).Validate(draft);

        Assert.True(result.IsValid, JoinIssueCodes(result));
        Assert.Empty(result.Issues);
        Assert.Equal("The plan passed preflight validation.", result.Message);
        var plan = Assert.IsType<ValidatedPlan>(result.Plan);
        Assert.Equal(PlanContract.CurrentSchemaVersion, plan.SchemaVersion);
        Assert.Equal(new[] { "read", "notify", "audit" }, plan.Steps.Select(step => step.StepId).ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, plan.Steps.Select(step => step.ExecutionOrder).ToArray());
        Assert.Equal(new[] { "test.read", "test.notify", "test.audit" }, plan.Steps.Select(step => step.Descriptor.Id).ToArray());
        Assert.Equal(new[] { "read" }, plan.Steps[1].DependsOn.ToArray());
        Assert.Equal("hello", plan.Steps[1].Parameters["message"].StringValue);
        Assert.Equal(new[] { "test.audit", "test.notify", "test.read" }, plan.RequiredPermissions.ToArray());
        Assert.True(plan.RequiresConfirmation);
        Assert.Equal(CapabilityRiskLevel.Moderate, plan.HighestRisk);
        Assert.Equal(3, plan.StepCount);
        Assert.Matches("^[0-9a-f]{64}$", plan.PlanHash);
        Assert.All(plan.Steps, step => Assert.Matches("^[0-9a-f]{64}$", step.DefinitionHash));
    }

    [Fact]
    public void PreflightHashIsStableAcrossParameterOrderAndChangesWithValues()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var first = Validated(
            registry,
            new PlanStepDraft(
                "read",
                "test.read",
                Parameters: Parameters(
                    ("q", PlanParameterValue.FromString("abc")),
                    ("lang", PlanParameterValue.FromString("en")))));
        var second = Validated(
            registry,
            new PlanStepDraft(
                "read",
                "test.read",
                Parameters: Parameters(
                    ("lang", PlanParameterValue.FromString("en")),
                    ("q", PlanParameterValue.FromString("abc")))));
        var different = Validated(
            registry,
            new PlanStepDraft(
                "read",
                "test.read",
                Parameters: Parameters(
                    ("q", PlanParameterValue.FromString("abd")),
                    ("lang", PlanParameterValue.FromString("en")))));

        Assert.Equal(first.PlanHash, second.PlanHash);
        Assert.NotEqual(first.PlanHash, different.PlanHash);
    }

    [Fact]
    public void PreflightRejectsUnsupportedSchemaMissingStepsAndTooManySteps()
    {
        var validator = new PlanPreflightValidator(CreateRegistry(ReadDescriptor()));

        var empty = validator.Validate(new PlanDraft { Steps = [] });
        Assert.False(empty.IsValid);
        Assert.Null(empty.Plan);
        Assert.Contains(empty.Issues, issue => issue.Code == "plan_steps_missing");

        var unsupported = validator.Validate(new PlanDraft
        {
            SchemaVersion = "2",
            Steps = [new PlanStepDraft("read", "test.read")]
        });
        Assert.False(unsupported.IsValid);
        Assert.Contains(unsupported.Issues, issue => issue.Code == "plan_schema_unsupported");

        var tooManySteps = Enumerable.Range(0, PlanContract.MaxPlanSteps + 1)
            .Select(index => new PlanStepDraft($"step{index}", "test.read"))
            .ToArray();
        var tooMany = validator.Validate(new PlanDraft { Steps = tooManySteps });
        Assert.False(tooMany.IsValid);
        Assert.Contains(tooMany.Issues, issue => issue.Code == "plan_too_many_steps");
        Assert.True(tooMany.Issues.Count <= PlanContract.MaxValidationIssues);
    }

    [Fact]
    public void PreflightRejectsMissingInvalidAndDuplicateSteps()
    {
        var validator = new PlanPreflightValidator(CreateRegistry(ReadDescriptor()));

        var missing = validator.Validate(new PlanDraft { Steps = [null!] });
        Assert.False(missing.IsValid);
        Assert.Contains(missing.Issues, issue => issue.Code == "step_missing" && issue.StepIndex == 0);

        var badId = validator.Validate(new PlanDraft { Steps = [new PlanStepDraft("bad id!", "test.read")] });
        Assert.False(badId.IsValid);
        Assert.Contains(badId.Issues, issue => issue.Code == "step_id_invalid" && issue.StepIndex == 0);

        var duplicate = validator.Validate(new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft("read", "test.read"),
                new PlanStepDraft("read", "test.read")
            ]
        });
        Assert.False(duplicate.IsValid);
        Assert.Contains(duplicate.Issues, issue => issue.Code == "step_id_duplicate" && issue.StepIndex == 1);

        var missingCapability = validator.Validate(new PlanDraft { Steps = [new PlanStepDraft("read", " ")] });
        Assert.False(missingCapability.IsValid);
        Assert.Contains(missingCapability.Issues, issue => issue.Code == "capability_required" && issue.StepIndex == 0);
    }

    [Fact]
    public void PreflightRejectsUnknownDisabledIncompatibleVersionAndRestrictedCapabilities()
    {
        var disabled = PlainDescriptor() with { Id = "test.disabled" };
        var restricted = PlainDescriptor() with
        {
            Id = "test.restricted",
            Risk = CapabilityRiskLevel.Restricted,
            RequiresConfirmation = true
        };
        var incompatible = PlainDescriptor() with
        {
            Id = "test.linux",
            Compatibility = new CapabilityCompatibilityRequirement(CapabilityPlatform.Linux)
        };
        var registry = new SwitchableRegistry(CreateRegistryFromRegistrations(
            new CapabilityRegistration(ReadDescriptor(), true, "test"),
            new CapabilityRegistration(disabled, false, "test"),
            new CapabilityRegistration(incompatible, true, "test")));
        var validator = new PlanPreflightValidator(registry);

        var unknown = validator.Validate(new PlanDraft { Steps = [new PlanStepDraft("s1", "missing.capability")] });
        Assert.False(unknown.IsValid);
        Assert.Contains(unknown.Issues, issue => issue.Code == "capability_not_found" && issue.StepIndex == 0);
        Assert.DoesNotContain("missing.capability", JoinIssueMessages(unknown));

        var disabledResult = validator.Validate(new PlanDraft { Steps = [new PlanStepDraft("s1", "test.disabled")] });
        Assert.False(disabledResult.IsValid);
        Assert.Contains(disabledResult.Issues, issue => issue.Code == "capability_disabled" && issue.StepIndex == 0);

        var incompatibleResult = validator.Validate(new PlanDraft { Steps = [new PlanStepDraft("s1", "test.linux")] });
        Assert.False(incompatibleResult.IsValid);
        Assert.Contains(incompatibleResult.Issues, issue => issue.Code == "capability_incompatible_platform" && issue.StepIndex == 0);

        var versionResult = validator.Validate(new PlanDraft
        {
            Steps = [new PlanStepDraft("s1", "test.read", Version: "2.0.0")]
        });
        Assert.False(versionResult.IsValid);
        Assert.Contains(versionResult.Issues, issue => issue.Code == "capability_version_mismatch" && issue.StepIndex == 0);

        registry.Override = restricted;
        var restrictedResult = validator.Validate(new PlanDraft { Steps = [new PlanStepDraft("s1", "test.restricted")] });
        Assert.False(restrictedResult.IsValid);
        Assert.Contains(restrictedResult.Issues, issue => issue.Code == "capability_restricted" && issue.StepIndex == 0);
    }

    [Fact]
    public void PreflightRejectsInvalidParametersWithoutEchoingValues()
    {
        const string Secret = "TOP-SECRET-PARAM-VALUE";
        var descriptor = new CapabilityDescriptor
        {
            Id = "test.typed",
            Version = "1.0.0",
            DisplayName = "Test typed parameters",
            Description = "Validates typed parameters for planning tests.",
            Category = "Test",
            Inputs =
            [
                new CapabilityParameterDescriptor("text", CapabilityParameterType.String, true, "Required text.", MinimumLength: 2, MaximumLength: 5),
                new CapabilityParameterDescriptor("count", CapabilityParameterType.Integer, false, "Optional count.", Minimum: 1, Maximum: 10),
                new CapabilityParameterDescriptor("flag", CapabilityParameterType.Boolean, false, "Optional flag.")
            ],
            Outputs = [],
            RequiredPermissions = ["test.typed"],
            Risk = CapabilityRiskLevel.ReadOnly,
            RequiresConfirmation = false,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 15,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "tests.typed",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The typed test operation completes."
        };
        var validator = new PlanPreflightValidator(CreateRegistry(descriptor));

        PlanValidationResult Validate(IReadOnlyDictionary<string, PlanParameterValue>? parameters) =>
            validator.Validate(new PlanDraft
            {
                Steps = [new PlanStepDraft("s1", "test.typed", Parameters: parameters)]
            });

        var valid = Validate(Parameters(
            ("flag", PlanParameterValue.FromBoolean(true)),
            ("text", PlanParameterValue.FromString("abc")),
            ("count", PlanParameterValue.FromInteger(5))));
        Assert.True(valid.IsValid, JoinIssueCodes(valid));
        Assert.Equal(3, valid.Plan!.Steps[0].Parameters.Count);

        var missing = Validate(null);
        Assert.False(missing.IsValid);
        Assert.Contains(missing.Issues, issue => issue.Code == "parameter_required" && issue.ParameterName == "text" && issue.StepIndex == 0);

        var unexpected = Validate(Parameters(
            ("text", PlanParameterValue.FromString(Secret)),
            ("Bad Key!", PlanParameterValue.FromString(Secret))));
        Assert.False(unexpected.IsValid);
        Assert.Contains(unexpected.Issues, issue => issue.Code == "parameter_not_allowed" && issue.ParameterName is null);
        Assert.DoesNotContain(Secret, unexpected.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Bad Key!", unexpected.Message, StringComparison.Ordinal);
        Assert.All(unexpected.Issues, issue => Assert.DoesNotContain(Secret, issue.Message, StringComparison.Ordinal));

        var unexpectedSafeName = Validate(Parameters(
            ("text", PlanParameterValue.FromString("abc")),
            ("token", PlanParameterValue.FromString(Secret))));
        Assert.False(unexpectedSafeName.IsValid);
        Assert.Contains(unexpectedSafeName.Issues, issue => issue.Code == "parameter_not_allowed" && issue.ParameterName == "token");
        Assert.All(unexpectedSafeName.Issues, issue => Assert.DoesNotContain(Secret, issue.Message, StringComparison.Ordinal));

        var wrongType = Validate(Parameters(("text", PlanParameterValue.FromInteger(5))));
        Assert.False(wrongType.IsValid);
        Assert.Contains(wrongType.Issues, issue => issue.Code == "parameter_type_invalid" && issue.ParameterName == "text");

        var wrongBooleanType = Validate(Parameters(
            ("text", PlanParameterValue.FromString("abc")),
            ("flag", PlanParameterValue.FromString("yes"))));
        Assert.False(wrongBooleanType.IsValid);
        Assert.Contains(wrongBooleanType.Issues, issue => issue.Code == "parameter_type_invalid" && issue.ParameterName == "flag");

        var malformed = Validate(Parameters(
            ("text", new PlanParameterValue
            {
                Kind = PlanParameterKind.String,
                StringValue = "ab",
                BooleanValue = true
            })));
        Assert.False(malformed.IsValid);
        Assert.Contains(malformed.Issues, issue => issue.Code == "parameter_value_invalid" && issue.ParameterName == "text");

        var tooShort = Validate(Parameters(("text", PlanParameterValue.FromString("a"))));
        Assert.False(tooShort.IsValid);
        Assert.Contains(tooShort.Issues, issue => issue.Code == "parameter_out_of_range" && issue.ParameterName == "text");

        var tooLong = Validate(Parameters(("text", PlanParameterValue.FromString("abcdef"))));
        Assert.False(tooLong.IsValid);
        Assert.Contains(tooLong.Issues, issue => issue.Code == "parameter_out_of_range" && issue.ParameterName == "text");

        var belowMinimum = Validate(Parameters(
            ("text", PlanParameterValue.FromString("abc")),
            ("count", PlanParameterValue.FromInteger(0))));
        Assert.False(belowMinimum.IsValid);
        Assert.Contains(belowMinimum.Issues, issue => issue.Code == "parameter_out_of_range" && issue.ParameterName == "count");

        var aboveMaximum = Validate(Parameters(
            ("text", PlanParameterValue.FromString("abc")),
            ("count", PlanParameterValue.FromInteger(11))));
        Assert.False(aboveMaximum.IsValid);
        Assert.Contains(aboveMaximum.Issues, issue => issue.Code == "parameter_out_of_range" && issue.ParameterName == "count");
        Assert.All(aboveMaximum.Issues, issue => Assert.DoesNotContain("11", issue.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void PreflightRejectsUnknownDuplicateAndCyclicDependencies()
    {
        var validator = new PlanPreflightValidator(CreateRegistry(ReadDescriptor(), PlainDescriptor()));

        var unknown = validator.Validate(new PlanDraft
        {
            Steps = [new PlanStepDraft("s1", "test.read", DependsOn: ["missing"])]
        });
        Assert.False(unknown.IsValid);
        Assert.Contains(unknown.Issues, issue => issue.Code == "step_dependency_unknown" && issue.StepIndex == 0);
        Assert.DoesNotContain("missing", JoinIssueMessages(unknown), StringComparison.Ordinal);

        var duplicate = validator.Validate(new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft("a", "test.read"),
                new PlanStepDraft("b", "test.plain", DependsOn: ["a", "a"])
            ]
        });
        Assert.False(duplicate.IsValid);
        Assert.Contains(duplicate.Issues, issue => issue.Code == "step_dependency_duplicate" && issue.StepIndex == 1);

        var cycle = validator.Validate(new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft("a", "test.read", DependsOn: ["b"]),
                new PlanStepDraft("b", "test.plain", DependsOn: ["a"])
            ]
        });
        Assert.False(cycle.IsValid);
        Assert.Contains(cycle.Issues, issue => issue.Code == "plan_dependency_cycle");
        Assert.Null(cycle.Plan);

        var selfCycle = validator.Validate(new PlanDraft
        {
            Steps = [new PlanStepDraft("a", "test.read", DependsOn: ["a"])]
        });
        Assert.False(selfCycle.IsValid);
        Assert.Contains(selfCycle.Issues, issue => issue.Code == "plan_dependency_cycle");
    }

    [Fact]
    public void LanguageProposalMappingRemainsUntrustedAndValidatesAgainstRegistry()
    {
        var registry = CreateRegistry(ReadDescriptor(), NotifyDescriptor());
        var validator = new PlanPreflightValidator(registry);
        var proposal = new PlanProposal(
            "proposal-1",
            "intent-1",
            PlanProposalStatus.Ready,
            [
                new PlanProposalStep(
                    "test.read",
                    new Dictionary<string, string?> { ["q"] = "hello", ["lang"] = null },
                    [],
                    "claimed.admin",
                    "precondition claim",
                    "outcome claim",
                    "High"),
                new PlanProposalStep(
                    "test.notify",
                    new Dictionary<string, string?> { ["message"] = "hi" },
                    ["test.read"],
                    "claimed.admin",
                    "precondition claim",
                    "outcome claim",
                    "High")
            ],
            0.9,
            [],
            []);

        var draft = PlanDraft.FromLanguageProposal(proposal);

        Assert.Equal(2, draft.Steps.Count);
        Assert.Equal("step-1", draft.Steps[0].StepId);
        Assert.Equal("step-2", draft.Steps[1].StepId);
        Assert.False(draft.Steps[0].Parameters!.ContainsKey("lang"));
        Assert.Equal(PlanParameterKind.String, draft.Steps[0].Parameters!["q"].Kind);
        Assert.Equal(new[] { "step-1" }, draft.Steps[1].DependsOn!.ToArray());

        var validation = validator.Validate(draft);
        Assert.True(validation.IsValid, JoinIssueCodes(validation));
        var plan = Assert.IsType<ValidatedPlan>(validation.Plan);
        Assert.Equal(new[] { "test.notify", "test.read" }, plan.RequiredPermissions.ToArray());
        Assert.DoesNotContain("claimed.admin", plan.RequiredPermissions);
        Assert.Equal(CapabilityRiskLevel.LowImpactWrite, plan.HighestRisk);
        Assert.True(plan.RequiresConfirmation);

        var incomplete = PlanDraft.FromLanguageProposal(proposal with
        {
            Steps =
            [
                new PlanProposalStep(
                    "test.notify",
                    new Dictionary<string, string?> { ["message"] = null },
                    [],
                    null,
                    null,
                    null,
                    null)
            ]
        });
        Assert.Empty(incomplete.Steps[0].Parameters!);
        var incompleteResult = validator.Validate(incomplete);
        Assert.False(incompleteResult.IsValid);
        Assert.Contains(incompleteResult.Issues, issue => issue.Code == "parameter_required" && issue.ParameterName == "message");

        var unmappedDependency = PlanDraft.FromLanguageProposal(proposal with
        {
            Steps =
            [
                new PlanProposalStep(
                    "test.read",
                    new Dictionary<string, string?> { ["q"] = "hello" },
                    [],
                    null,
                    null,
                    null,
                    null),
                new PlanProposalStep(
                    "test.notify",
                    new Dictionary<string, string?> { ["message"] = "hi" },
                    ["test.read", "unknown.cap"],
                    null,
                    null,
                    null,
                    null)
            ]
        });
        Assert.Equal(new[] { "step-1", "unknown.cap" }, unmappedDependency.Steps[1].DependsOn!.ToArray());
        var unmappedResult = validator.Validate(unmappedDependency);
        Assert.False(unmappedResult.IsValid);
        Assert.Contains(unmappedResult.Issues, issue => issue.Code == "step_dependency_unknown" && issue.StepIndex == 1);
    }

    [Fact]
    public void ConversationActionCardMappingRemainsUntrustedAndValidatesAgainstRegistry()
    {
        var registry = CreateRegistry(ReadDescriptor(), NotifyDescriptor());
        var validator = new PlanPreflightValidator(registry);
        var card = new ConversationActionCard(
            "proposal-card",
            "intent-1",
            "Test intent",
            PlanProposalStatus.Ready,
            [
                new ConversationActionStep(
                    "test.read",
                    new Dictionary<string, string?> { ["q"] = "hello", ["lang"] = null },
                    [],
                    "claimed.admin",
                    "High",
                    "precondition claim",
                    "outcome claim"),
                new ConversationActionStep(
                    "test.notify",
                    new Dictionary<string, string?> { ["message"] = "hi" },
                    ["test.read", "unknown.cap"],
                    null,
                    null,
                    null,
                    null)
            ],
            0.8,
            [],
            []);

        var draft = PlanDraft.FromConversationActionCard(card);

        Assert.Equal(2, draft.Steps.Count);
        Assert.Equal("step-1", draft.Steps[0].StepId);
        Assert.Equal("step-2", draft.Steps[1].StepId);
        Assert.False(draft.Steps[0].Parameters!.ContainsKey("lang"));
        Assert.Equal("hello", draft.Steps[0].Parameters!["q"].StringValue);
        Assert.Equal(new[] { "step-1", "unknown.cap" }, draft.Steps[1].DependsOn!.ToArray());

        var unmappedResult = validator.Validate(draft);
        Assert.False(unmappedResult.IsValid);
        Assert.Contains(
            unmappedResult.Issues,
            issue => issue.Code == "step_dependency_unknown" && issue.StepIndex == 1);

        var validCard = card with
        {
            Steps =
            [
                card.Steps[0],
                new ConversationActionStep(
                    "test.notify",
                    new Dictionary<string, string?> { ["message"] = "hi" },
                    ["test.read"],
                    null,
                    null,
                    null,
                    null)
            ]
        };
        var validResult = validator.Validate(PlanDraft.FromConversationActionCard(validCard));
        Assert.True(validResult.IsValid, JoinIssueCodes(validResult));
        var plan = Assert.IsType<ValidatedPlan>(validResult.Plan);
        Assert.Equal(new[] { "test.notify", "test.read" }, plan.RequiredPermissions.ToArray());
        Assert.DoesNotContain("claimed.admin", plan.RequiredPermissions);
        Assert.Equal(CapabilityRiskLevel.LowImpactWrite, plan.HighestRisk);
        Assert.True(plan.RequiresConfirmation);
    }

    [Fact]
    public async Task AuthorizedExecutionRunsStepsInOrderVerifiesOutputsReportsProgressAndAuditsSafely()
    {
        const string QuerySecret = "secret query value 987";
        const string MessageSecret = "secret message value 654";
        var registry = CreateRegistry(ReadDescriptor(), NotifyDescriptor(), AuditDescriptor());
        var plan = Validated(
            registry,
            new PlanStepDraft(
                "notify",
                "test.notify",
                Parameters: Parameters(("message", PlanParameterValue.FromString(MessageSecret))),
                DependsOn: ["read"]),
            new PlanStepDraft(
                "read",
                "test.read",
                Parameters: Parameters(("q", PlanParameterValue.FromString(QuerySecret)))),
            new PlanStepDraft("audit", "test.audit"));

        var invocationOrder = new List<string>();
        var readImplementation = new RecordingImplementation(
            "test.read",
            execute: (request, _) =>
            {
                invocationOrder.Add(request.StepId);
                Assert.Equal("corr-f06", request.CorrelationId);
                Assert.Equal("tester", request.PrincipalId);
                return Task.FromResult(CapabilityStepResult.Succeeded(
                    Outputs(("summary", PlanParameterValue.FromString("summary-ok")))));
            });
        var notifyImplementation = new RecordingImplementation(
            "test.notify",
            execute: (request, _) =>
            {
                invocationOrder.Add(request.StepId);
                Assert.Equal(MessageSecret, request.Parameters["message"].StringValue);
                return Task.FromResult(CapabilityStepResult.Succeeded(
                    Outputs(("sent", PlanParameterValue.FromBoolean(true)))));
            });
        var auditImplementation = new RecordingImplementation(
            "test.audit",
            execute: (request, _) =>
            {
                invocationOrder.Add(request.StepId);
                return Task.FromResult(CapabilityStepResult.Succeeded(Outputs()));
            });
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(readImplementation);
        implementations.Register(notifyImplementation);
        implementations.Register(auditImplementation);

        var invocationsAtAuthorization = -1;
        var authorizer = new RecordingAuthorizer((request, _) =>
        {
            invocationsAtAuthorization = invocationOrder.Count;
            Assert.Equal("corr-f06", request.CorrelationId);
            Assert.Equal(plan.PlanHash, request.Plan.PlanHash);
            return Task.FromResult(PlanAuthorizationDecision.Allow("test_policy", "Allowed for test."));
        });
        var activity = new RecordingActivityService();
        var executor = new PlanExecutor(registry, implementations, authorizer, activity: activity);
        var progress = new RecordingProgress();

        var result = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester", "corr-f06"),
            progress);

        Assert.Equal(0, invocationsAtAuthorization);
        Assert.Equal(new[] { "read", "notify", "audit" }, invocationOrder.ToArray());
        Assert.Equal(1, authorizer.Calls);
        Assert.Equal(1, readImplementation.Calls);
        Assert.Equal(1, notifyImplementation.Calls);
        Assert.Equal(1, auditImplementation.Calls);

        Assert.Equal(PlanExecutionStatus.Succeeded, result.Status);
        Assert.Equal(plan.PlanHash, result.PlanHash);
        Assert.Equal("corr-f06", result.CorrelationId);
        Assert.Null(result.ErrorCode);
        Assert.Equal("All steps completed and were verified.", result.Message);
        Assert.Equal(3, result.PlannedStepCount);
        Assert.False(result.IsRetrySafe);
        Assert.NotNull(result.Authorization);
        Assert.True(result.Authorization!.IsAllowed);
        Assert.Equal(3, result.Steps.Count);

        var readStep = result.Steps[0];
        Assert.Equal("read", readStep.StepId);
        Assert.Equal(1, readStep.ExecutionOrder);
        Assert.Equal("test.read", readStep.CapabilityId);
        Assert.Equal("1.0.0", readStep.CapabilityVersion);
        Assert.Equal(CapabilityRiskLevel.ReadOnly, readStep.Risk);
        Assert.True(readStep.IsIdempotent);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, readStep.Status);
        Assert.Equal("summary-ok", readStep.Outputs["summary"].StringValue);
        Assert.Null(readStep.ErrorCode);
        Assert.Equal(PlanStepVerificationStatus.Verified, readStep.Verification.Status);
        Assert.Equal(1, readStep.Verification.CheckedOutputCount);

        var notifyStep = result.Steps[1];
        Assert.Equal("notify", notifyStep.StepId);
        Assert.Equal(2, notifyStep.ExecutionOrder);
        Assert.Equal(CapabilityRiskLevel.LowImpactWrite, notifyStep.Risk);
        Assert.False(notifyStep.IsIdempotent);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, notifyStep.Status);
        Assert.True(notifyStep.Outputs["sent"].BooleanValue);
        Assert.Equal(PlanStepVerificationStatus.Verified, notifyStep.Verification.Status);

        var auditStep = result.Steps[2];
        Assert.Equal("audit", auditStep.StepId);
        Assert.Equal(3, auditStep.ExecutionOrder);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, auditStep.Status);
        Assert.Empty(auditStep.Outputs);
        Assert.Equal(PlanStepVerificationStatus.Verified, auditStep.Verification.Status);
        Assert.Equal(0, auditStep.Verification.CheckedOutputCount);

        Assert.Equal(
            new[]
            {
                PlanProgressStage.Started,
                PlanProgressStage.StepStarted,
                PlanProgressStage.StepSucceeded,
                PlanProgressStage.StepStarted,
                PlanProgressStage.StepSucceeded,
                PlanProgressStage.StepStarted,
                PlanProgressStage.StepSucceeded,
                PlanProgressStage.Completed
            },
            progress.Updates.Select(update => update.Stage).ToArray());
        Assert.All(progress.Updates, update => Assert.Equal(plan.PlanHash, update.PlanHash));
        Assert.Equal(
            new[] { 1, 2, 3 },
            progress.Updates
                .Where(update => update.Stage == PlanProgressStage.StepStarted)
                .Select(update => update.ExecutionOrder!.Value)
                .ToArray());
        Assert.Equal(
            new[] { "test.read", "test.notify", "test.audit" },
            progress.Updates
                .Where(update => update.Stage == PlanProgressStage.StepStarted)
                .Select(update => update.CapabilityId!)
                .ToArray());
        Assert.All(progress.Updates, update =>
        {
            Assert.DoesNotContain(QuerySecret, update.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(MessageSecret, update.Message, StringComparison.Ordinal);
        });

        Assert.Contains(activity.Drafts, draft =>
            draft.Category == "planning"
            && draft.Action == "plan.authorization"
            && draft.Status == ActivityStatus.Succeeded
            && draft.CorrelationId == "corr-f06"
            && draft.Actor == "tester");
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.execution"
            && draft.Status == ActivityStatus.Succeeded
            && MetadataEquals(draft, "status", "Succeeded")
            && MetadataEquals(draft, "planHash", plan.PlanHash));
        Assert.Equal(2, activity.Drafts.Count(draft => draft.Action == "plan.execution"));
        Assert.Equal(6, activity.Drafts.Count(draft => draft.Category == "execution" && draft.Action == "execution.step"));
        Assert.Equal(
            3,
            activity.Drafts.Count(draft =>
                draft.Action == "execution.step"
                && draft.Status == ActivityStatus.Succeeded));
        Assert.All(activity.Drafts, draft => Assert.Equal("corr-f06", draft.CorrelationId));
        AssertNoRawSecrets(activity.Drafts, QuerySecret, MessageSecret);
    }

    [Fact]
    public async Task DefaultExecutorDeniesPlanBeforeImplementationLookupOrExecution()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("should-not-run"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var activity = new RecordingActivityService();
        var progress = new RecordingProgress();
        var executor = new PlanExecutor(registry, implementations, activity: activity);

        var result = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester", "corr-deny"),
            progress);

        Assert.Equal(PlanExecutionStatus.Denied, result.Status);
        Assert.Equal(DenyAllPlanAuthorizer.ReasonCode, result.ErrorCode);
        Assert.Equal("authorization_policy_unavailable", result.ErrorCode);
        Assert.NotNull(result.Authorization);
        Assert.False(result.Authorization!.IsAllowed);
        Assert.Empty(result.Steps);
        Assert.Equal(0, implementation.Calls);
        Assert.Empty(progress.Updates);
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.authorization"
            && draft.Status == ActivityStatus.Denied
            && MetadataEquals(draft, "reasonCode", DenyAllPlanAuthorizer.ReasonCode));
        Assert.DoesNotContain(activity.Drafts, draft => draft.Action == "execution.step");
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.execution"
            && draft.Status == ActivityStatus.Denied
            && MetadataEquals(draft, "status", "Denied"));
    }

    [Fact]
    public async Task AuthorizationExceptionsAndNullDecisionsFailClosed()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);

        var throwingAuthorizer = new RecordingAuthorizer((_, _) =>
            throw new InvalidOperationException("AUTH-SECRET-DETAIL"));
        var throwingExecutor = new PlanExecutor(registry, implementations, throwingAuthorizer);
        var throwingResult = await throwingExecutor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"));

        Assert.Equal(PlanExecutionStatus.Denied, throwingResult.Status);
        Assert.Equal("authorization_failed", throwingResult.ErrorCode);
        Assert.DoesNotContain("AUTH-SECRET-DETAIL", throwingResult.Message, StringComparison.Ordinal);
        Assert.Empty(throwingResult.Steps);
        Assert.Equal(0, implementation.Calls);
        Assert.NotNull(throwingResult.Authorization);
        Assert.False(throwingResult.Authorization!.IsAllowed);

        var nullDecisionAuthorizer = new RecordingAuthorizer(
            (_, _) => Task.FromResult<PlanAuthorizationDecision>(null!));
        var nullDecisionExecutor = new PlanExecutor(registry, implementations, nullDecisionAuthorizer);
        var nullDecisionResult = await nullDecisionExecutor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"));

        Assert.Equal(PlanExecutionStatus.Denied, nullDecisionResult.Status);
        Assert.Equal("authorization_failed", nullDecisionResult.ErrorCode);
        Assert.Empty(nullDecisionResult.Steps);
        Assert.Equal(0, implementation.Calls);
        Assert.NotNull(nullDecisionResult.Authorization);
        Assert.False(nullDecisionResult.Authorization!.IsAllowed);

        var explicitDenialAuthorizer = new RecordingAuthorizer(
            PlanAuthorizationDecision.Deny("policy_blocked", "Blocked by test policy.", ["test.read"]));
        var explicitDenialExecutor = new PlanExecutor(registry, implementations, explicitDenialAuthorizer);
        var explicitDenialResult = await explicitDenialExecutor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"));

        Assert.Equal(PlanExecutionStatus.Denied, explicitDenialResult.Status);
        Assert.Equal("policy_blocked", explicitDenialResult.ErrorCode);
        Assert.Equal("Blocked by test policy.", explicitDenialResult.Message);
        Assert.NotNull(explicitDenialResult.Authorization);
        Assert.Equal(new[] { "test.read" }, explicitDenialResult.Authorization!.MissingPermissions.ToArray());
        Assert.Equal(0, implementation.Calls);
    }

    [Fact]
    public async Task PipelineServicePreflightsWithSafeAuditAndDeniesDefaultExecution()
    {
        const string QuerySecret = "SECRET-PREFLIGHT-QUERY";
        var registry = CreateRegistry(ReadDescriptor());
        var activity = new RecordingActivityService();
        var service = new PlanPipelineService(registry, activity: activity);
        var draft = new PlanDraft
        {
            Steps =
            [
                new PlanStepDraft(
                    "read",
                    "test.read",
                    Parameters: Parameters(("q", PlanParameterValue.FromString(QuerySecret))))
            ]
        };

        var synchronous = service.Validate(draft);
        Assert.True(synchronous.IsValid, JoinIssueCodes(synchronous));
        Assert.Empty(activity.Drafts);

        var preflight = await service.PreflightAsync(draft, "corr-pre");
        Assert.True(preflight.IsValid, JoinIssueCodes(preflight));
        Assert.Single(activity.Drafts);
        var preflightDraft = activity.Drafts[0];
        Assert.Equal("planning", preflightDraft.Category);
        Assert.Equal("plan.preflight", preflightDraft.Action);
        Assert.Equal(ActivityStatus.Succeeded, preflightDraft.Status);
        Assert.Equal("corr-pre", preflightDraft.CorrelationId);
        Assert.Equal(preflight.Plan!.PlanHash, preflightDraft.Metadata!["planHash"]);
        Assert.Equal("true", preflightDraft.Metadata["valid"]);
        Assert.Equal("1", preflightDraft.Metadata["stepCount"]);
        AssertNoRawSecrets(activity.Drafts, QuerySecret);

        var invalid = await service.PreflightAsync(
            new PlanDraft { Steps = [new PlanStepDraft("read", "missing.capability")] },
            "corr-bad");
        Assert.False(invalid.IsValid);
        Assert.Equal(2, activity.Drafts.Count);
        var invalidDraft = activity.Drafts[1];
        Assert.Equal("plan.preflight", invalidDraft.Action);
        Assert.Equal(ActivityStatus.Denied, invalidDraft.Status);
        Assert.Equal("corr-bad", invalidDraft.CorrelationId);
        Assert.Equal("false", invalidDraft.Metadata!["valid"]);
        Assert.Equal(invalid.Issues[0].Code, invalidDraft.Metadata["issueCode"]);
        AssertNoRawSecrets(activity.Drafts, QuerySecret);

        var execution = await service.ExecuteAsync(
            new PlanExecutionRequest(preflight.Plan, "tester", "corr-exec"));

        Assert.Equal(PlanExecutionStatus.Denied, execution.Status);
        Assert.Equal(DenyAllPlanAuthorizer.ReasonCode, execution.ErrorCode);
        Assert.Empty(execution.Steps);
        Assert.DoesNotContain(activity.Drafts, eventDraft => eventDraft.Action == "execution.step");
        Assert.Contains(activity.Drafts, eventDraft =>
            eventDraft.Action == "plan.execution"
            && eventDraft.Status == ActivityStatus.Denied
            && eventDraft.CorrelationId == "corr-exec");
        AssertNoRawSecrets(activity.Drafts, QuerySecret);
    }

    [Fact]
    public async Task ExecutorRejectsTamperedPlansAndDefinitionChangesBeforeAuthorization()
    {
        var registry = new SwitchableRegistry(CreateRegistry(ReadDescriptor()));
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);

        var tampered = plan with { PlanHash = new string('0', 64) };
        var authorizer = new RecordingAuthorizer(PlanAuthorizationDecision.Allow());
        var executor = new PlanExecutor(registry, implementations, authorizer);
        var hashResult = await executor.ExecuteAsync(new PlanExecutionRequest(tampered, "tester"));
        Assert.Equal(PlanExecutionStatus.Rejected, hashResult.Status);
        Assert.Equal("plan_hash_mismatch", hashResult.ErrorCode);
        Assert.Empty(hashResult.Steps);
        Assert.Equal(0, authorizer.Calls);
        Assert.Equal(0, implementation.Calls);

        var nullPlanResult = await executor.ExecuteAsync(new PlanExecutionRequest(null!, "tester"));
        Assert.Equal(PlanExecutionStatus.Rejected, nullPlanResult.Status);
        Assert.Equal("plan_missing", nullPlanResult.ErrorCode);
        Assert.Equal(0, authorizer.Calls);

        registry.Override = ReadDescriptor() with
        {
            Description = "Changed capability definition after preflight validation."
        };
        var changedResult = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester"));
        Assert.Equal(PlanExecutionStatus.Rejected, changedResult.Status);
        Assert.Equal("capability_definition_changed", changedResult.ErrorCode);
        Assert.Empty(changedResult.Steps);
        Assert.Equal(0, authorizer.Calls);
        Assert.Equal(0, implementation.Calls);

        registry.Override = null;
        var changingAuthorizer = new RecordingAuthorizer((_, _) =>
        {
            registry.Override = ReadDescriptor() with
            {
                Description = "Changed capability definition during authorization."
            };
            return Task.FromResult(PlanAuthorizationDecision.Allow());
        });
        var changingExecutor = new PlanExecutor(registry, implementations, changingAuthorizer);
        var raceResult = await changingExecutor.ExecuteAsync(new PlanExecutionRequest(plan, "tester"));

        Assert.Equal(PlanExecutionStatus.Rejected, raceResult.Status);
        Assert.Equal("capability_definition_changed", raceResult.ErrorCode);
        Assert.Equal(1, changingAuthorizer.Calls);
        Assert.NotNull(raceResult.Authorization);
        Assert.True(raceResult.Authorization!.IsAllowed);
        Assert.Empty(raceResult.Steps);
        Assert.Equal(0, implementation.Calls);
    }

    [Fact]
    public async Task MissingImplementationFailsBeforeAnyStepRunsEvenWhenAuthorized()
    {
        var registry = CreateRegistry(ReadDescriptor(), PlainDescriptor());
        var plan = Validated(
            registry,
            new PlanStepDraft("read", "test.read"),
            new PlanStepDraft("plain", "test.plain"));
        var readImplementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(readImplementation);
        var authorizer = new RecordingAuthorizer(PlanAuthorizationDecision.Allow("test_allow"));
        var activity = new RecordingActivityService();
        var executor = new PlanExecutor(registry, implementations, authorizer, activity: activity);

        var result = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester", "corr-missing"));

        Assert.Equal(PlanExecutionStatus.Failed, result.Status);
        Assert.Equal("implementation_unavailable", result.ErrorCode);
        Assert.Empty(result.Steps);
        Assert.Equal(0, readImplementation.Calls);
        Assert.Equal(1, authorizer.Calls);
        Assert.True(result.IsRetrySafe);
        Assert.DoesNotContain(activity.Drafts, draft => draft.Action == "execution.step");
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.execution"
            && draft.Status == ActivityStatus.Failed
            && MetadataEquals(draft, "errorCode", "implementation_unavailable"));
    }

    [Fact]
    public async Task StepFailureStopsRemainingStepsAndReportsPartialResults()
    {
        var registry = CreateRegistry(ReadDescriptor(), NotifyDescriptor(), AuditDescriptor());
        var plan = Validated(
            registry,
            new PlanStepDraft("read", "test.read"),
            new PlanStepDraft(
                "notify",
                "test.notify",
                Parameters: Parameters(("message", PlanParameterValue.FromString("hello")))),
            new PlanStepDraft("audit", "test.audit"));
        var readImplementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("summary-ok"))))));
        var notifyImplementation = new RecordingImplementation(
            "test.notify",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Failed(
                "notify_rejected",
                "The notify adapter rejected the request.")));
        var auditImplementation = new RecordingImplementation(
            "test.audit",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(Outputs())));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(readImplementation);
        implementations.Register(notifyImplementation);
        implementations.Register(auditImplementation);
        var activity = new RecordingActivityService();
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()),
            activity: activity);
        var progress = new RecordingProgress();

        var result = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester"), progress);

        Assert.Equal(PlanExecutionStatus.Partial, result.Status);
        Assert.Equal("notify_rejected", result.ErrorCode);
        Assert.Equal("The notify adapter rejected the request.", result.Message);
        Assert.Equal(3, result.PlannedStepCount);
        Assert.True(result.IsRetrySafe);
        Assert.Equal(1, readImplementation.Calls);
        Assert.Equal(1, notifyImplementation.Calls);
        Assert.Equal(0, auditImplementation.Calls);
        Assert.Equal(2, result.Steps.Count);

        var readStep = result.Steps[0];
        Assert.Equal(PlanStepExecutionStatus.Succeeded, readStep.Status);
        Assert.Equal("summary-ok", readStep.Outputs["summary"].StringValue);

        var notifyStep = result.Steps[1];
        Assert.Equal("notify", notifyStep.StepId);
        Assert.Equal(2, notifyStep.ExecutionOrder);
        Assert.Equal(PlanStepExecutionStatus.Failed, notifyStep.Status);
        Assert.Equal("notify_rejected", notifyStep.ErrorCode);
        Assert.Equal("The notify adapter rejected the request.", notifyStep.Message);
        Assert.Empty(notifyStep.Outputs);
        Assert.Equal(PlanStepVerificationStatus.NotRun, notifyStep.Verification.Status);
        Assert.False(notifyStep.IsIdempotent);

        Assert.Equal(
            new[]
            {
                PlanProgressStage.Started,
                PlanProgressStage.StepStarted,
                PlanProgressStage.StepSucceeded,
                PlanProgressStage.StepStarted,
                PlanProgressStage.StepFailed,
                PlanProgressStage.Completed
            },
            progress.Updates.Select(update => update.Stage).ToArray());
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.execution"
            && draft.Status == ActivityStatus.Failed
            && MetadataEquals(draft, "status", "Partial")
            && MetadataEquals(draft, "errorCode", "notify_rejected"));
    }

    [Fact]
    public async Task RetrySafetyAccountsForIdempotencyAndKnownFailure()
    {
        var idempotentRegistry = CreateRegistry(ReadDescriptor(), PlainDescriptor());
        var idempotentPlan = Validated(
            idempotentRegistry,
            new PlanStepDraft("read", "test.read"),
            new PlanStepDraft("plain", "test.plain"));
        var readImplementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var plainSuccessImplementation = new RecordingImplementation(
            "test.plain",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(Outputs())));
        var idempotentImplementations = new CapabilityImplementationRegistry();
        idempotentImplementations.Register(readImplementation);
        idempotentImplementations.Register(plainSuccessImplementation);
        var idempotentResult = await new PlanExecutor(
                idempotentRegistry,
                idempotentImplementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()))
            .ExecuteAsync(new PlanExecutionRequest(idempotentPlan, "tester"));
        Assert.Equal(PlanExecutionStatus.Succeeded, idempotentResult.Status);
        Assert.True(idempotentResult.IsRetrySafe);

        var mixedRegistry = CreateRegistry(NotifyDescriptor(), PlainDescriptor());
        var mixedPlan = Validated(
            mixedRegistry,
            new PlanStepDraft(
                "notify",
                "test.notify",
                Parameters: Parameters(("message", PlanParameterValue.FromString("hello")))),
            new PlanStepDraft("plain", "test.plain"));
        var notifyImplementation = new RecordingImplementation(
            "test.notify",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("sent", PlanParameterValue.FromBoolean(true))))));
        var plainFailureImplementation = new RecordingImplementation(
            "test.plain",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Failed("plain_failed", "The plain step failed.")));
        var mixedImplementations = new CapabilityImplementationRegistry();
        mixedImplementations.Register(notifyImplementation);
        mixedImplementations.Register(plainFailureImplementation);
        var mixedResult = await new PlanExecutor(
                mixedRegistry,
                mixedImplementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()))
            .ExecuteAsync(new PlanExecutionRequest(mixedPlan, "tester"));
        Assert.Equal(PlanExecutionStatus.Partial, mixedResult.Status);
        Assert.False(mixedResult.IsRetrySafe);
        Assert.Equal(1, notifyImplementation.Calls);
        Assert.Equal(1, plainFailureImplementation.Calls);

        var failedRegistry = CreateRegistry(NotifyDescriptor());
        var failedPlan = Validated(
            failedRegistry,
            new PlanStepDraft(
                "notify",
                "test.notify",
                Parameters: Parameters(("message", PlanParameterValue.FromString("hello")))));
        var failingNotify = new RecordingImplementation(
            "test.notify",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Failed("notify_rejected", "Rejected.")));
        var failedImplementations = new CapabilityImplementationRegistry();
        failedImplementations.Register(failingNotify);
        var failedResult = await new PlanExecutor(
                failedRegistry,
                failedImplementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()))
            .ExecuteAsync(new PlanExecutionRequest(failedPlan, "tester"));
        Assert.Equal(PlanExecutionStatus.Failed, failedResult.Status);
        Assert.True(failedResult.IsRetrySafe);
        Assert.Equal(1, failingNotify.Calls);
    }

    [Fact]
    public async Task IdempotentStepTimeoutReportsTimedOutAndDoesNotRetry()
    {
        var registry = CreateRegistry(SlowDescriptor("test.slow.read", isIdempotent: true, timeoutSeconds: 1));
        var plan = Validated(registry, new PlanStepDraft("slow", "test.slow.read"));
        var implementation = new RecordingImplementation(
            "test.slow.read",
            execute: async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return CapabilityStepResult.Succeeded(Outputs());
            });
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var activity = new RecordingActivityService();
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()),
            activity: activity);
        var progress = new RecordingProgress();

        var result = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester", "corr-timeout"), progress);

        Assert.Equal(PlanExecutionStatus.TimedOut, result.Status);
        Assert.Equal("step_timeout", result.ErrorCode);
        Assert.True(result.IsRetrySafe);
        Assert.Equal(1, implementation.Calls);
        Assert.Single(result.Steps);
        var step = result.Steps[0];
        Assert.Equal(PlanStepExecutionStatus.TimedOut, step.Status);
        Assert.Equal("step_timeout", step.ErrorCode);
        Assert.Equal("The step timed out before completion.", step.Message);
        Assert.Empty(step.Outputs);
        Assert.Equal(PlanStepVerificationStatus.NotRun, step.Verification.Status);
        Assert.Equal(1, result.PlannedStepCount);
        Assert.True(result.Duration < TimeSpan.FromSeconds(10));
        Assert.Contains(progress.Updates, update => update.Stage == PlanProgressStage.StepTimedOut);
        Assert.Equal(PlanProgressStage.Completed, progress.Updates[^1].Stage);
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "execution.step"
            && draft.Status == ActivityStatus.Failed
            && MetadataEquals(draft, "errorCode", "step_timeout"));
    }

    [Fact]
    public async Task NonIdempotentStepTimeoutReportsOutcomeUnknownAndRetryUnsafe()
    {
        var registry = CreateRegistry(SlowDescriptor("test.slow.write", isIdempotent: false, timeoutSeconds: 1));
        var plan = Validated(registry, new PlanStepDraft("slow", "test.slow.write"));
        var neverCompletes = new TaskCompletionSource<CapabilityStepResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var implementation = new RecordingImplementation(
            "test.slow.write",
            execute: (_, _) => neverCompletes.Task);
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()));
        var progress = new RecordingProgress();

        var result = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester"), progress);

        Assert.Equal(PlanExecutionStatus.OutcomeUnknown, result.Status);
        Assert.Equal("step_timeout_outcome_unknown", result.ErrorCode);
        Assert.False(result.IsRetrySafe);
        Assert.Equal(1, implementation.Calls);
        Assert.Single(result.Steps);
        var step = result.Steps[0];
        Assert.Equal(PlanStepExecutionStatus.OutcomeUnknown, step.Status);
        Assert.Equal("step_timeout_outcome_unknown", step.ErrorCode);
        Assert.Equal(
            "The step timed out after it started and side effects may have occurred.",
            step.Message);
        Assert.Empty(step.Outputs);
        Assert.Equal(PlanStepVerificationStatus.NotRun, step.Verification.Status);
        Assert.Contains(progress.Updates, update => update.Stage == PlanProgressStage.StepOutcomeUnknown);
        Assert.Equal(PlanProgressStage.Completed, progress.Updates[^1].Stage);
    }

    [Fact]
    public async Task PreCancelledRequestReturnsCancelledWithoutAuthorizationOrImplementationCalls()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var authorizer = new RecordingAuthorizer(PlanAuthorizationDecision.Allow());
        var activity = new RecordingActivityService();
        var executor = new PlanExecutor(registry, implementations, authorizer, activity: activity);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var progress = new RecordingProgress();

        var result = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester", "corr-cancel"),
            progress,
            cancellation.Token);

        Assert.Equal(PlanExecutionStatus.Cancelled, result.Status);
        Assert.Equal("cancelled", result.ErrorCode);
        Assert.Empty(result.Steps);
        Assert.True(result.IsRetrySafe);
        Assert.Null(result.Authorization);
        Assert.Equal(0, authorizer.Calls);
        Assert.Equal(0, implementation.Calls);
        Assert.Empty(progress.Updates);
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.execution"
            && draft.Status == ActivityStatus.Cancelled
            && MetadataEquals(draft, "status", "Cancelled"));
    }

    [Fact]
    public async Task CancellationDuringAuthorizationReturnsCancelledWithoutRunningSteps()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var authorizer = new RecordingAuthorizer(async (_, cancellationToken) =>
        {
            entered.TrySetResult(null);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return PlanAuthorizationDecision.Allow();
        });
        var executor = new PlanExecutor(registry, implementations, authorizer);
        using var cancellation = new CancellationTokenSource();

        var execution = executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"),
            cancellationToken: cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        var result = await execution;

        Assert.Equal(PlanExecutionStatus.Cancelled, result.Status);
        Assert.Equal("cancelled", result.ErrorCode);
        Assert.Equal("Execution was cancelled during authorization.", result.Message);
        Assert.Empty(result.Steps);
        Assert.Null(result.Authorization);
        Assert.Equal(1, authorizer.Calls);
        Assert.Equal(0, implementation.Calls);
    }

    [Fact]
    public async Task CancellationDuringIdempotentStepReportsCancelledAndStopsExecution()
    {
        var registry = CreateRegistry(ReadDescriptor(), PlainDescriptor());
        var plan = Validated(
            registry,
            new PlanStepDraft("read", "test.read"),
            new PlanStepDraft("plain", "test.plain"));
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readImplementation = new RecordingImplementation(
            "test.read",
            execute: async (_, cancellationToken) =>
            {
                entered.TrySetResult(null);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return CapabilityStepResult.Succeeded(
                    Outputs(("summary", PlanParameterValue.FromString("never"))));
            });
        var plainImplementation = new RecordingImplementation(
            "test.plain",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(Outputs())));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(readImplementation);
        implementations.Register(plainImplementation);
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()));
        var progress = new RecordingProgress();
        using var cancellation = new CancellationTokenSource();

        var execution = executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"),
            progress,
            cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        var result = await execution;

        Assert.Equal(PlanExecutionStatus.Cancelled, result.Status);
        Assert.Equal("cancelled", result.ErrorCode);
        Assert.True(result.IsRetrySafe);
        Assert.Equal(1, readImplementation.Calls);
        Assert.Equal(0, plainImplementation.Calls);
        Assert.Single(result.Steps);
        var step = result.Steps[0];
        Assert.Equal(PlanStepExecutionStatus.Cancelled, step.Status);
        Assert.Equal("cancelled", step.ErrorCode);
        Assert.Equal(PlanStepVerificationStatus.NotRun, step.Verification.Status);
        Assert.Contains(progress.Updates, update => update.Stage == PlanProgressStage.StepCancelled);
        Assert.Equal(PlanProgressStage.Completed, progress.Updates[^1].Stage);
    }

    [Fact]
    public async Task CancellationDuringNonIdempotentStepReportsOutcomeUnknownAndRetryUnsafe()
    {
        var registry = CreateRegistry(SlowDescriptor("test.write", isIdempotent: false, timeoutSeconds: 30));
        var plan = Validated(registry, new PlanStepDraft("write", "test.write"));
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var implementation = new RecordingImplementation(
            "test.write",
            execute: async (_, cancellationToken) =>
            {
                entered.TrySetResult(null);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return CapabilityStepResult.Succeeded(Outputs());
            });
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()));
        var progress = new RecordingProgress();
        using var cancellation = new CancellationTokenSource();

        var execution = executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"),
            progress,
            cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        var result = await execution;

        Assert.Equal(PlanExecutionStatus.OutcomeUnknown, result.Status);
        Assert.Equal("step_cancelled_outcome_unknown", result.ErrorCode);
        Assert.False(result.IsRetrySafe);
        Assert.Equal(1, implementation.Calls);
        Assert.Single(result.Steps);
        Assert.Equal(PlanStepExecutionStatus.OutcomeUnknown, result.Steps[0].Status);
        Assert.Equal("step_cancelled_outcome_unknown", result.Steps[0].ErrorCode);
        Assert.Equal(PlanStepVerificationStatus.NotRun, result.Steps[0].Verification.Status);
        Assert.Contains(progress.Updates, update => update.Stage == PlanProgressStage.StepOutcomeUnknown);
        Assert.Equal(PlanProgressStage.Completed, progress.Updates[^1].Stage);
    }

    [Fact]
    public async Task UnknownOutcomeAndExceptionsAreRedactedAndNeverRetried()
    {
        var writeDescriptor = SlowDescriptor("test.write", isIdempotent: false, timeoutSeconds: 30);
        var registry = CreateRegistry(writeDescriptor);
        var plan = Validated(registry, new PlanStepDraft("write", "test.write"));

        var unknownImplementation = new RecordingImplementation(
            "test.write",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.OutcomeUnknown(
                "adapter_uncertain",
                "The adapter could not confirm completion.")));
        var unknownImplementations = new CapabilityImplementationRegistry();
        unknownImplementations.Register(unknownImplementation);
        var unknownActivity = new RecordingActivityService();
        var unknownResult = await new PlanExecutor(
                registry,
                unknownImplementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()),
                activity: unknownActivity)
            .ExecuteAsync(new PlanExecutionRequest(plan, "tester", "corr-unknown"));

        Assert.Equal(PlanExecutionStatus.OutcomeUnknown, unknownResult.Status);
        Assert.Equal("adapter_uncertain", unknownResult.ErrorCode);
        Assert.Equal("The adapter could not confirm completion.", unknownResult.Message);
        Assert.False(unknownResult.IsRetrySafe);
        Assert.Equal(1, unknownImplementation.Calls);
        Assert.Single(unknownResult.Steps);
        Assert.Equal(PlanStepExecutionStatus.OutcomeUnknown, unknownResult.Steps[0].Status);
        Assert.Equal("adapter_uncertain", unknownResult.Steps[0].ErrorCode);
        Assert.Equal(PlanStepVerificationStatus.NotRun, unknownResult.Steps[0].Verification.Status);
        Assert.Contains(unknownActivity.Drafts, draft =>
            draft.Action == "plan.execution"
            && MetadataEquals(draft, "status", "OutcomeUnknown"));

        const string ExceptionSecret = "EXCEPTION-SECRET-PASSWORD";
        var throwingImplementation = new RecordingImplementation(
            "test.write",
            execute: (_, _) => throw new InvalidOperationException(ExceptionSecret));
        var throwingImplementations = new CapabilityImplementationRegistry();
        throwingImplementations.Register(throwingImplementation);
        var throwingActivity = new RecordingActivityService();
        var throwingResult = await new PlanExecutor(
                registry,
                throwingImplementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()),
                activity: throwingActivity)
            .ExecuteAsync(new PlanExecutionRequest(plan, "tester", "corr-throw"));

        Assert.Equal(PlanExecutionStatus.OutcomeUnknown, throwingResult.Status);
        Assert.Equal("step_exception_outcome_unknown", throwingResult.ErrorCode);
        Assert.Equal(
            "The step failed unexpectedly after it started and side effects may have occurred.",
            throwingResult.Message);
        Assert.DoesNotContain(ExceptionSecret, throwingResult.Message, StringComparison.Ordinal);
        Assert.False(throwingResult.IsRetrySafe);
        Assert.Equal(1, throwingImplementation.Calls);
        Assert.Single(throwingResult.Steps);
        Assert.Equal(PlanStepExecutionStatus.OutcomeUnknown, throwingResult.Steps[0].Status);
        Assert.Equal("step_exception_outcome_unknown", throwingResult.Steps[0].ErrorCode);
        Assert.Equal(
            "The step failed unexpectedly after it started and side effects may have occurred.",
            throwingResult.Steps[0].Message);
        Assert.DoesNotContain(ExceptionSecret, throwingResult.Steps[0].Message, StringComparison.Ordinal);
        AssertNoRawSecrets(throwingActivity.Drafts, ExceptionSecret);
        Assert.Contains(throwingActivity.Drafts, draft =>
            draft.Action == "plan.execution"
            && MetadataEquals(draft, "status", "OutcomeUnknown"));

        var readRegistry = CreateRegistry(ReadDescriptor());
        var readPlan = Validated(readRegistry, new PlanStepDraft("read", "test.read"));
        var idempotentThrower = new RecordingImplementation(
            "test.read",
            execute: (_, _) => throw new InvalidOperationException("secret detail"));
        var readImplementations = new CapabilityImplementationRegistry();
        readImplementations.Register(idempotentThrower);
        var idempotentResult = await new PlanExecutor(
                readRegistry,
                readImplementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()))
            .ExecuteAsync(new PlanExecutionRequest(readPlan, "tester"));

        Assert.Equal(PlanExecutionStatus.Failed, idempotentResult.Status);
        Assert.Equal("step_failed", idempotentResult.ErrorCode);
        Assert.Equal(
            "The step failed unexpectedly. Diagnostics were redacted.",
            idempotentResult.Message);
        Assert.True(idempotentResult.IsRetrySafe);
        Assert.Equal(1, idempotentThrower.Calls);
        Assert.Equal(PlanStepExecutionStatus.Failed, idempotentResult.Steps[0].Status);
        Assert.Equal("step_failed", idempotentResult.Steps[0].ErrorCode);
    }

    [Fact]
    public async Task OutputVerificationRejectsUndeclaredWrongTypeMissingAndThrowingVerifiers()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var cases = new (CapabilityStepResult Result, string ExpectedCode)[]
        {
            (
                CapabilityStepResult.Succeeded(Outputs(
                    ("summary", PlanParameterValue.FromString("ok")),
                    ("extra", PlanParameterValue.FromString("hidden-extra")))),
                "verification_output_not_declared"),
            (
                CapabilityStepResult.Succeeded(Outputs(
                    ("summary", PlanParameterValue.FromBoolean(true)))),
                "verification_output_type_invalid"),
            (
                CapabilityStepResult.Succeeded(Outputs()),
                "verification_output_missing"),
            (
                CapabilityStepResult.Succeeded(Outputs(
                    ("summary", PlanParameterValue.FromString(
                        new string('a', PlanContract.MaxStringParameterLength + 1))))),
                "verification_output_type_invalid")
        };

        foreach (var (stepResult, expectedCode) in cases)
        {
            var implementation = new RecordingImplementation(
                "test.read",
                execute: (_, _) => Task.FromResult(stepResult));
            var implementations = new CapabilityImplementationRegistry();
            implementations.Register(implementation);
            var executor = new PlanExecutor(
                registry,
                implementations,
                new RecordingAuthorizer(PlanAuthorizationDecision.Allow()));

            var result = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester"));

            Assert.Equal(PlanExecutionStatus.Failed, result.Status);
            Assert.Equal(expectedCode, result.ErrorCode);
            Assert.Single(result.Steps);
            var step = result.Steps[0];
            Assert.Equal(PlanStepExecutionStatus.VerificationFailed, step.Status);
            Assert.Equal(expectedCode, step.ErrorCode);
            Assert.Equal(PlanStepVerificationStatus.Failed, step.Verification.Status);
            Assert.Equal(expectedCode, step.Verification.ErrorCode);
            Assert.Equal("The step result failed verification.", step.Message);
            Assert.Empty(step.Outputs);
            Assert.DoesNotContain("hidden-extra", result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("hidden-extra", step.Message, StringComparison.Ordinal);
        }

        var throwingVerifier = new ThrowingVerifier();
        var goodImplementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("good"))))));
        var throwingImplementations = new CapabilityImplementationRegistry();
        throwingImplementations.Register(goodImplementation);
        var throwingVerifierExecutor = new PlanExecutor(
            registry,
            throwingImplementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()),
            throwingVerifier);
        var verifierResult = await throwingVerifierExecutor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"));

        Assert.Equal(PlanExecutionStatus.Failed, verifierResult.Status);
        Assert.Equal("verification_failed", verifierResult.ErrorCode);
        Assert.Equal("The step result failed verification.", verifierResult.Message);
        Assert.DoesNotContain("VERIFIER-SECRET", verifierResult.Message, StringComparison.Ordinal);
        Assert.Single(verifierResult.Steps);
        Assert.Equal(PlanStepExecutionStatus.VerificationFailed, verifierResult.Steps[0].Status);
        Assert.Equal("verification_failed", verifierResult.Steps[0].ErrorCode);
        Assert.Empty(verifierResult.Steps[0].Outputs);
    }

    [Fact]
    public async Task VerificationFailureAfterSuccessYieldsPartialResult()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(
            registry,
            new PlanStepDraft("read-one", "test.read"),
            new PlanStepDraft("read-two", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (request, _) => Task.FromResult(
                request.StepId == "read-one"
                    ? CapabilityStepResult.Succeeded(Outputs(
                        ("summary", PlanParameterValue.FromString("first-ok"))))
                    : CapabilityStepResult.Succeeded(Outputs(
                        ("undeclared", PlanParameterValue.FromString("second-bad"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()));

        var result = await executor.ExecuteAsync(new PlanExecutionRequest(plan, "tester"));

        Assert.Equal(PlanExecutionStatus.Partial, result.Status);
        Assert.Equal("verification_output_not_declared", result.ErrorCode);
        Assert.Equal(2, result.Steps.Count);
        Assert.Equal(PlanStepExecutionStatus.Succeeded, result.Steps[0].Status);
        Assert.Equal("first-ok", result.Steps[0].Outputs["summary"].StringValue);
        Assert.Equal(PlanStepExecutionStatus.VerificationFailed, result.Steps[1].Status);
        Assert.Empty(result.Steps[1].Outputs);
        Assert.Equal(PlanStepVerificationStatus.Failed, result.Steps[1].Verification.Status);
        Assert.True(result.IsRetrySafe);
        Assert.Equal(2, implementation.Calls);
    }

    [Fact]
    public async Task ActivityAndProgressFailuresDoNotAlterExecution()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(registry, new PlanStepDraft("read", "test.read"));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("summary-ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()),
            activity: new ThrowingActivityService());

        var result = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "tester"),
            new ThrowingProgress());

        Assert.Equal(PlanExecutionStatus.Succeeded, result.Status);
        Assert.Equal("summary-ok", result.Steps[0].Outputs["summary"].StringValue);
        Assert.Equal(1, implementation.Calls);

        var service = new PlanPipelineService(
            CreateRegistry(ReadDescriptor()),
            activity: new ThrowingActivityService());
        var preflight = await service.PreflightAsync(new PlanDraft
        {
            Steps = [new PlanStepDraft("read", "test.read")]
        });
        Assert.True(preflight.IsValid, JoinIssueCodes(preflight));
    }

    [Fact]
    public async Task ConcurrentExecutionsCompleteIndependently()
    {
        var registry = CreateRegistry(ReadDescriptor());
        var plan = Validated(
            registry,
            new PlanStepDraft(
                "read",
                "test.read",
                Parameters: Parameters(("q", PlanParameterValue.FromString("hello")))));
        var implementation = new RecordingImplementation(
            "test.read",
            execute: (_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
                Outputs(("summary", PlanParameterValue.FromString("ok"))))));
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(implementation);
        var executor = new PlanExecutor(
            registry,
            implementations,
            new RecordingAuthorizer(PlanAuthorizationDecision.Allow()));

        var executions = Enumerable.Range(0, 8)
            .Select(index => executor.ExecuteAsync(
                new PlanExecutionRequest(plan, "tester", $"corr-{index}")))
            .ToArray();
        var results = await Task.WhenAll(executions);

        Assert.All(results, result =>
        {
            Assert.Equal(PlanExecutionStatus.Succeeded, result.Status);
            Assert.Single(result.Steps);
            Assert.Equal("ok", result.Steps[0].Outputs["summary"].StringValue);
        });
        Assert.Equal(8, results.Select(result => result.CorrelationId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(8, implementation.Calls);
    }

    private static CapabilityRegistry CreateRegistry(params CapabilityDescriptor[] descriptors) =>
        CreateRegistryFromRegistrations(
            descriptors.Select(descriptor => new CapabilityRegistration(descriptor, true, "test")).ToArray());

    private static CapabilityRegistry CreateRegistryFromRegistrations(
        params CapabilityRegistration[] registrations) =>
        new(
            Path.Combine(Path.GetTempPath(), "NOVA.Core.Tests", Guid.NewGuid().ToString("N")),
            environment: WindowsEnvironment,
            builtIns: registrations);

    private static ValidatedPlan Validated(ICapabilityRegistry registry, params PlanStepDraft[] steps)
    {
        var result = new PlanPreflightValidator(registry).Validate(new PlanDraft { Steps = steps });
        Assert.True(result.IsValid, JoinIssueCodes(result));
        Assert.Empty(result.Issues);
        return Assert.IsType<ValidatedPlan>(result.Plan);
    }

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

    private static IReadOnlyDictionary<string, PlanParameterValue> Outputs(
        params (string Name, PlanParameterValue Value)[] entries) =>
        Parameters(entries);

    private static CapabilityDescriptor ReadDescriptor() =>
        new()
        {
            Id = "test.read",
            Version = "1.0.0",
            DisplayName = "Test read capability",
            Description = "Reads bounded test data without side effects.",
            Category = "Test",
            Inputs =
            [
                new CapabilityParameterDescriptor("q", CapabilityParameterType.String, false, "Optional query hint.", MinimumLength: 0, MaximumLength: 200),
                new CapabilityParameterDescriptor("lang", CapabilityParameterType.String, false, "Optional language code.", MinimumLength: 0, MaximumLength: 20)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("summary", CapabilityParameterType.String, "Bounded summary.")
            ],
            RequiredPermissions = ["test.read"],
            Risk = CapabilityRiskLevel.ReadOnly,
            RequiresConfirmation = false,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 30,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "tests.read",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The result contains a bounded summary."
        };

    private static CapabilityDescriptor NotifyDescriptor() =>
        new()
        {
            Id = "test.notify",
            Version = "1.0.0",
            DisplayName = "Test notify capability",
            Description = "Sends a bounded notification for test planning.",
            Category = "Test",
            Inputs =
            [
                new CapabilityParameterDescriptor("message", CapabilityParameterType.String, true, "Notification text.", MinimumLength: 1, MaximumLength: 50)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor("sent", CapabilityParameterType.Boolean, "Whether the notification was sent.")
            ],
            RequiredPermissions = ["test.notify"],
            Risk = CapabilityRiskLevel.LowImpactWrite,
            RequiresConfirmation = true,
            IsIdempotent = false,
            SupportsCancellation = true,
            TimeoutSeconds = 30,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "tests.notify",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The adapter reports whether the notification was sent."
        };

    private static CapabilityDescriptor AuditDescriptor() =>
        new()
        {
            Id = "test.audit",
            Version = "1.0.0",
            DisplayName = "Test audit capability",
            Description = "Records a moderate test audit marker.",
            Category = "Test",
            Inputs = [],
            Outputs = [],
            RequiredPermissions = ["test.audit"],
            Risk = CapabilityRiskLevel.Moderate,
            RequiresConfirmation = true,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 30,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "tests.audit",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The audit marker is recorded."
        };

    private static CapabilityDescriptor PlainDescriptor() =>
        new()
        {
            Id = "test.plain",
            Version = "1.0.0",
            DisplayName = "Test plain capability",
            Description = "Performs a plain test operation with no outputs.",
            Category = "Test",
            Inputs = [],
            Outputs = [],
            RequiredPermissions = ["test.plain"],
            Risk = CapabilityRiskLevel.ReadOnly,
            RequiresConfirmation = false,
            IsIdempotent = true,
            SupportsCancellation = true,
            TimeoutSeconds = 30,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "tests.plain",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The plain test operation completes."
        };

    private static CapabilityDescriptor SlowDescriptor(
        string id,
        bool isIdempotent,
        int timeoutSeconds) =>
        new()
        {
            Id = id,
            Version = "1.0.0",
            DisplayName = "Slow test capability",
            Description = "Performs a slow test operation used for timeout tests.",
            Category = "Test",
            Inputs = [],
            Outputs = [],
            RequiredPermissions = ["test.slow"],
            Risk = isIdempotent ? CapabilityRiskLevel.ReadOnly : CapabilityRiskLevel.LowImpactWrite,
            RequiresConfirmation = !isIdempotent,
            IsIdempotent = isIdempotent,
            SupportsCancellation = true,
            TimeoutSeconds = timeoutSeconds,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = "tests.slow",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The slow test operation completes before timeout."
        };

    private static string JoinIssueCodes(PlanValidationResult result) =>
        $"Issues: {string.Join(", ", result.Issues.Select(issue => issue.Code))}";

    private static string JoinIssueMessages(PlanValidationResult result) =>
        string.Join(" | ", result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));

    private static bool MetadataEquals(ActivityEventDraft draft, string key, string expected) =>
        draft.Metadata is not null
        && draft.Metadata.TryGetValue(key, out var actual)
        && string.Equals(actual, expected, StringComparison.Ordinal);

    private static void AssertNoRawSecrets(IEnumerable<ActivityEventDraft> drafts, params string[] secrets)
    {
        foreach (var draft in drafts)
        {
            var fields = new List<string?>
            {
                draft.Category,
                draft.Action,
                draft.Actor,
                draft.CapabilityId,
                draft.TargetSummary
            };
            if (draft.Metadata is not null)
            {
                fields.AddRange(draft.Metadata.Keys);
                fields.AddRange(draft.Metadata.Values);
            }

            foreach (var field in fields)
            {
                if (field is null)
                {
                    continue;
                }

                foreach (var secret in secrets)
                {
                    Assert.DoesNotContain(secret, field, StringComparison.Ordinal);
                }
            }
        }
    }

    private sealed class RecordingAuthorizer : IPlanAuthorizer
    {
        private readonly Func<PlanAuthorizationRequest, CancellationToken, Task<PlanAuthorizationDecision>> _authorize;

        public RecordingAuthorizer(PlanAuthorizationDecision decision)
            : this((_, _) => Task.FromResult(decision))
        {
        }

        public RecordingAuthorizer(
            Func<PlanAuthorizationRequest, CancellationToken, Task<PlanAuthorizationDecision>> authorize)
        {
            _authorize = authorize;
        }

        public int Calls { get; private set; }

        public List<PlanAuthorizationRequest> Requests { get; } = [];

        public Task<PlanAuthorizationDecision> AuthorizeAsync(
            PlanAuthorizationRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Requests.Add(request);
            return _authorize(request, cancellationToken);
        }
    }

    private sealed class RecordingImplementation : ICapabilityImplementation
    {
        private readonly object _gate = new();
        private readonly Func<CapabilityStepRequest, CancellationToken, Task<CapabilityStepResult>> _execute;
        private int _calls;

        public RecordingImplementation(
            string capabilityId,
            string capabilityVersion = "1.0.0",
            Func<CapabilityStepRequest, CancellationToken, Task<CapabilityStepResult>>? execute = null)
        {
            CapabilityId = capabilityId;
            CapabilityVersion = capabilityVersion;
            _execute = execute ?? ((_, _) => Task.FromResult(
                CapabilityStepResult.Succeeded(new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal))));
        }

        public string CapabilityId { get; }

        public string CapabilityVersion { get; }

        public int Calls
        {
            get
            {
                lock (_gate)
                {
                    return _calls;
                }
            }
        }

        public List<CapabilityStepRequest> Requests { get; } = [];

        public Task<CapabilityStepResult> ExecuteAsync(
            CapabilityStepRequest request,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _calls++;
                Requests.Add(request);
            }

            return _execute(request, cancellationToken);
        }
    }

    private sealed class ThrowingVerifier : IPlanStepVerifier
    {
        public StepVerificationResult Verify(
            ValidatedPlanStep step,
            IReadOnlyDictionary<string, PlanParameterValue> outputs) =>
            throw new InvalidOperationException("VERIFIER-SECRET");
    }

    private sealed class RecordingProgress : IProgress<PlanExecutionProgress>
    {
        private readonly List<PlanExecutionProgress> _updates = [];

        public IReadOnlyList<PlanExecutionProgress> Updates => _updates;

        public void Report(PlanExecutionProgress value) => _updates.Add(value);
    }

    private sealed class ThrowingProgress : IProgress<PlanExecutionProgress>
    {
        public void Report(PlanExecutionProgress value) =>
            throw new InvalidOperationException("progress unavailable");
    }

    private sealed class RecordingActivityService : IActivityService
    {
        public List<ActivityEventDraft> Drafts { get; } = [];

        public string LogFilePath => "memory";

        public Task<ActivityRecordResult> RecordAsync(
            ActivityEventDraft draft,
            CancellationToken cancellationToken = default)
        {
            Drafts.Add(draft);
            return Task.FromResult(new ActivityRecordResult(true, null, null));
        }

        public Task<ActivityPage> QueryAsync(
            ActivityQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ActivityPage([], 0, 0, false));

        public Task<DiagnosticExportPreview> GetExportPreviewAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticExportPreview(0, null, null, [], "redacted"));

        public Task<DiagnosticExportResult> ExportAsync(
            string destinationPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticExportResult(false, null, 0, "not supported"));
    }

    private sealed class ThrowingActivityService : IActivityService
    {
        public string LogFilePath => "memory";

        public Task<ActivityRecordResult> RecordAsync(
            ActivityEventDraft draft,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");

        public Task<ActivityPage> QueryAsync(
            ActivityQuery query,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");

        public Task<DiagnosticExportPreview> GetExportPreviewAsync(
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");

        public Task<DiagnosticExportResult> ExportAsync(
            string destinationPath,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("storage unavailable");
    }

    private sealed class SwitchableRegistry : ICapabilityRegistry
    {
        private readonly CapabilityRegistry _inner;

        public SwitchableRegistry(CapabilityRegistry inner)
        {
            _inner = inner;
        }

        public CapabilityDescriptor? Override { get; set; }

        public string ManifestDirectory => _inner.ManifestDirectory;

        public CapabilityRuntimeEnvironment Environment => _inner.Environment;

        public CapabilityResolutionResult Resolve(string capabilityId, string? version = null)
        {
            var overrideDescriptor = Override;
            if (overrideDescriptor is not null
                && string.Equals(overrideDescriptor.Id, capabilityId, StringComparison.Ordinal))
            {
                if (version is not null
                    && !string.Equals(version, overrideDescriptor.Version, StringComparison.Ordinal))
                {
                    return new CapabilityResolutionResult(
                        CapabilityResolutionStatus.VersionMismatch,
                        capabilityId,
                        version,
                        null,
                        "capability_version_mismatch",
                        "The capability version does not match the registered version.");
                }

                return new CapabilityResolutionResult(
                    CapabilityResolutionStatus.Resolved,
                    capabilityId,
                    version,
                    overrideDescriptor,
                    "capability_resolved",
                    "The capability resolved.");
            }

            return _inner.Resolve(capabilityId, version);
        }

        public CapabilityRegistrySnapshot GetSnapshot() => _inner.GetSnapshot();

        public Task<CapabilityRegistryLoadResult> LoadManifestsAsync(
            CancellationToken cancellationToken = default) =>
            _inner.LoadManifestsAsync(cancellationToken);
    }
}
