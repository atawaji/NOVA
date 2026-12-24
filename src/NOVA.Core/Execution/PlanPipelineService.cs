using System.Globalization;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Core.Activity;

namespace NOVA.Core.Execution;

/// <summary>
/// Application-facing plan pipeline service. It exposes declarative plan preflight
/// validation and the authorized executor gate while recording privacy-minimized
/// planning audit events. Callers supply the authorization gate; when omitted the
/// executor still denies every plan. Production composes the F07 policy authorizer
/// and the F09 Windows bindings; any capability without a bound implementation fails
/// closed at the executor implementation gate.
/// </summary>
public sealed class PlanPipelineService
{
    private readonly PlanPreflightValidator _validator;
    private readonly PlanExecutor _executor;
    private readonly IActivityService? _activity;

    /// <summary>Creates a plan pipeline service over the capability registry.</summary>
    /// <param name="registry">Capability registry used for metadata resolution.</param>
    /// <param name="authorizer">Optional authorization gate; defaults to deny-all.</param>
    /// <param name="implementations">Optional implementation lookup; defaults to empty.</param>
    /// <param name="verifier">Optional step output verifier; defaults to declared-output verification.</param>
    /// <param name="activity">Optional activity service for privacy-safe audit events.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is null.</exception>
    public PlanPipelineService(
        ICapabilityRegistry registry,
        IPlanAuthorizer? authorizer = null,
        ICapabilityImplementationLookup? implementations = null,
        IPlanStepVerifier? verifier = null,
        IActivityService? activity = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _validator = new PlanPreflightValidator(registry);
        _executor = new PlanExecutor(registry, implementations, authorizer, verifier, activity);
        _activity = activity;
    }

    /// <summary>Validates a declarative plan draft synchronously without audit side effects.</summary>
    /// <param name="draft">Untrusted declarative plan draft.</param>
    /// <returns>The preflight validation result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is null.</exception>
    public PlanValidationResult Validate(PlanDraft draft) => _validator.Validate(draft);

    /// <summary>
    /// Validates a declarative plan draft and records a privacy-safe preflight audit
    /// event. No plan step is executed by preflight.
    /// </summary>
    /// <param name="draft">Untrusted declarative plan draft.</param>
    /// <param name="correlationId">Optional correlation identifier; generated when absent.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The preflight validation result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is null.</exception>
    public async Task<PlanValidationResult> PreflightAsync(
        PlanDraft draft,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        cancellationToken.ThrowIfCancellationRequested();

        var correlation = string.IsNullOrWhiteSpace(correlationId)
            ? Guid.NewGuid().ToString("N")
            : correlationId.Trim();
        var result = _validator.Validate(draft);
        await RecordPreflightActivitySafeAsync(result, correlation).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Executes a canonical validated plan through the preflight and authorization
    /// gate. When no authorizer is supplied the default configuration denies all plans.
    /// </summary>
    /// <param name="request">Execution request containing the validated plan.</param>
    /// <param name="progress">Optional progress receiver.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The typed execution result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public Task<PlanExecutionResult> ExecuteAsync(
        PlanExecutionRequest request,
        IProgress<PlanExecutionProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        _executor.ExecuteAsync(request, progress, cancellationToken);

    private async Task RecordPreflightActivitySafeAsync(PlanValidationResult result, string correlationId)
    {
        if (_activity is null)
        {
            return;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["valid"] = result.IsValid ? "true" : "false",
            ["stepCount"] = (result.Plan?.Steps.Count ?? 0).ToString(CultureInfo.InvariantCulture),
            ["issueCount"] = result.Issues.Count.ToString(CultureInfo.InvariantCulture),
            ["issueCode"] = result.Issues.FirstOrDefault()?.Code ?? "none"
        };
        if (result.Plan is not null)
        {
            metadata["planHash"] = result.Plan.PlanHash;
            metadata["risk"] = result.Plan.HighestRisk.ToString();
            metadata["requiresConfirmation"] = result.Plan.RequiresConfirmation ? "true" : "false";
            metadata["permissionCount"] = result.Plan.RequiredPermissions.Count.ToString(CultureInfo.InvariantCulture);
        }

        try
        {
            await _activity.RecordAsync(new ActivityEventDraft(
                "planning",
                "plan.preflight",
                result.IsValid ? ActivityStatus.Succeeded : ActivityStatus.Denied,
                result.IsValid ? ActivitySeverity.Information : ActivitySeverity.Warning,
                Actor: "system",
                TargetSummary: "plan preflight",
                Metadata: metadata,
                CorrelationId: correlationId)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Audit failures must never break preflight validation.
        }
    }
}
