using NOVA.Contracts.Activity;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Core.Activity;
using NOVA.Core.Capabilities;
using NOVA.Core.Execution;

namespace NOVA.Core.Tests;

internal static class AuthorizationTestSupport
{
    public static CapabilityRuntimeEnvironment WindowsEnvironment { get; } = new(
        CapabilityPlatform.Windows,
        new Version(10, 0, 26300),
        CapabilityArchitecture.X64);

    public static CapabilityDescriptor Descriptor(
        string id,
        string? permission = null,
        CapabilityRiskLevel risk = CapabilityRiskLevel.ReadOnly,
        bool? requiresConfirmation = null,
        bool? isIdempotent = null,
        string? displayName = null) =>
        new()
        {
            Id = id,
            Version = "1.0.0",
            DisplayName = displayName ?? $"Test capability {id}",
            Description = $"Bounded test capability {id} used for authorization tests.",
            Category = "Test",
            Inputs =
            [
                new CapabilityParameterDescriptor(
                    "target",
                    CapabilityParameterType.String,
                    false,
                    "Optional bounded target for exact-plan review tests.",
                    MinimumLength: 0,
                    MaximumLength: 200)
            ],
            Outputs =
            [
                new CapabilityOutputFieldDescriptor(
                    "summary",
                    CapabilityParameterType.String,
                    "Bounded summary output.")
            ],
            RequiredPermissions = [permission ?? id],
            Risk = risk,
            RequiresConfirmation = requiresConfirmation ?? risk != CapabilityRiskLevel.ReadOnly,
            IsIdempotent = isIdempotent ?? risk == CapabilityRiskLevel.ReadOnly,
            SupportsCancellation = true,
            TimeoutSeconds = 30,
            ImplementationKind = CapabilityImplementationKind.CSharp,
            ImplementationReference = $"tests.{id.Replace('.', '_')}",
            Dependencies = [],
            Compatibility = CapabilityCompatibilityRequirement.Any,
            VerificationStrategy = "The result contains a bounded summary."
        };

    public static CapabilityRegistry CreateRegistry(params CapabilityDescriptor[] descriptors) =>
        new(
            Path.Combine(Path.GetTempPath(), "NOVA.Core.Tests", Guid.NewGuid().ToString("N")),
            environment: WindowsEnvironment,
            builtIns: descriptors
                .Select(descriptor => new CapabilityRegistration(descriptor, true, "test"))
                .ToArray());

    public static ValidatedPlan Validated(ICapabilityRegistry registry, params PlanStepDraft[] steps)
    {
        var result = new PlanPreflightValidator(registry).Validate(new PlanDraft { Steps = steps });
        if (!result.IsValid || result.Plan is null)
        {
            var codes = string.Join(", ", result.Issues.Select(issue => issue.Code));
            throw new InvalidOperationException($"Test plan was expected to validate: {codes}");
        }

        return result.Plan;
    }

    public static IReadOnlyDictionary<string, PlanParameterValue> Parameters(
        params (string Name, PlanParameterValue Value)[] entries)
    {
        var values = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        foreach (var (name, value) in entries)
        {
            values[name] = value;
        }

        return values;
    }

    public static IReadOnlyDictionary<string, PlanParameterValue> Outputs(
        params (string Name, PlanParameterValue Value)[] entries) => Parameters(entries);

    public static IReadOnlyDictionary<string, PlanParameterValue> EmptyParameters() =>
        new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);

    public static ValidatedPlan ManualPlan(
        CapabilityDescriptor descriptor,
        string stepId = "step",
        IReadOnlyDictionary<string, PlanParameterValue>? parameters = null)
    {
        var definitionHash = PlanCanonicalizer.ComputeDefinitionHash(descriptor);
        var step = new ValidatedPlanStep(
            stepId,
            1,
            descriptor,
            definitionHash,
            parameters ?? EmptyParameters(),
            Array.Empty<string>());
        var steps = new[] { step };
        var required = (descriptor.RequiredPermissions ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();
        var plan = new ValidatedPlan(
            PlanContract.CurrentSchemaVersion,
            string.Empty,
            steps,
            required,
            descriptor.RequiresConfirmation || descriptor.Risk != CapabilityRiskLevel.ReadOnly,
            descriptor.Risk);
        return plan with
        {
            PlanHash = PlanCanonicalizer.ComputePlanHash(plan.SchemaVersion, plan.Steps)
        };
    }
}

internal sealed class AuthorizationClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class AuthorizationActivityRecorder : IActivityService
{
    private readonly object _sync = new();
    private readonly List<ActivityEventDraft> _drafts = [];

    public string LogFilePath => "memory";

    public ActivityEventDraft[] Drafts
    {
        get
        {
            lock (_sync)
            {
                return _drafts.ToArray();
            }
        }
    }

    public Task<ActivityRecordResult> RecordAsync(
        ActivityEventDraft draft,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _drafts.Add(draft);
        }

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

internal sealed class ThrowingAuthorizationActivity : IActivityService
{
    public string LogFilePath => "memory";

    public Task<ActivityRecordResult> RecordAsync(
        ActivityEventDraft draft,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("activity unavailable");

    public Task<ActivityPage> QueryAsync(
        ActivityQuery query,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("activity unavailable");

    public Task<DiagnosticExportPreview> GetExportPreviewAsync(
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("activity unavailable");

    public Task<DiagnosticExportResult> ExportAsync(
        string destinationPath,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("activity unavailable");
}

internal sealed class AuthorizationImplementation : ICapabilityImplementation
{
    private readonly object _sync = new();
    private readonly Func<CapabilityStepRequest, CancellationToken, Task<CapabilityStepResult>> _execute;
    private int _calls;
    private readonly List<CapabilityStepRequest> _requests = [];

    public AuthorizationImplementation(
        string capabilityId,
        string capabilityVersion = "1.0.0",
        Func<CapabilityStepRequest, CancellationToken, Task<CapabilityStepResult>>? execute = null)
    {
        CapabilityId = capabilityId;
        CapabilityVersion = capabilityVersion;
        _execute = execute ?? ((_, _) => Task.FromResult(CapabilityStepResult.Succeeded(
            AuthorizationTestSupport.Outputs(
                ("summary", PlanParameterValue.FromString("ok"))))));
    }

    public string CapabilityId { get; }

    public string CapabilityVersion { get; }

    public int Calls
    {
        get
        {
            lock (_sync)
            {
                return _calls;
            }
        }
    }

    public CapabilityStepRequest[] Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

    public Task<CapabilityStepResult> ExecuteAsync(
        CapabilityStepRequest request,
        CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _calls++;
            _requests.Add(request);
        }

        return _execute(request, cancellationToken);
    }
}
