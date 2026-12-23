using NOVA.Core.Activity;
using System.Globalization;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Execution;

namespace NOVA.Core.Authorization;

/// <summary>
/// Production plan authorizer that combines the deny-by-default policy engine, the
/// persistent permission service and exact-plan single-use confirmation tokens. It
/// loads a fresh permission snapshot for every decision so revoked grants take effect
/// immediately, consumes a confirmation token only after permission and privilege
/// prerequisites pass, and records a privacy-safe authorization audit decision.
/// Exceptions fail closed.
/// </summary>
public sealed class PlanAuthorizer : IPlanAuthorizer
{
    private readonly IPermissionService _permissions;
    private readonly IConfirmationService _confirmations;
    private readonly PlanPolicyEngine _policy;
    private readonly TimeProvider _timeProvider;
    private readonly IActivityService? _activity;

    /// <summary>Creates a plan authorizer.</summary>
    /// <param name="permissions">Permission grant service used for every authorization request.</param>
    /// <param name="confirmations">Exact-plan confirmation service.</param>
    /// <param name="timeProvider">Optional clock for policy decision timestamps.</param>
    /// <param name="activity">Optional activity service for privacy-safe authorization audit records.</param>
    /// <param name="policy">Optional policy engine; defaults to the deny-by-default engine.</param>
    /// <exception cref="ArgumentNullException"><paramref name="permissions"/> or <paramref name="confirmations"/> is null.</exception>
    public PlanAuthorizer(
        IPermissionService permissions,
        IConfirmationService confirmations,
        TimeProvider? timeProvider = null,
        IActivityService? activity = null,
        PlanPolicyEngine? policy = null)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(confirmations);
        _permissions = permissions;
        _confirmations = confirmations;
        _policy = policy ?? new PlanPolicyEngine();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _activity = activity;
    }

    /// <inheritdoc />
    public async Task<PlanAuthorizationDecision> AuthorizeAsync(
        PlanAuthorizationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var principal = AuthorizationSyntax.NormalizePrincipal(request.PrincipalId);
            PermissionSnapshot? permissions = null;
            if (AuthorizationSyntax.IsValidPrincipal(principal))
            {
                permissions = await _permissions
                    .GetPermissionsAsync(principal, cancellationToken)
                    .ConfigureAwait(false);
            }

            var prerequisites = _policy.EvaluatePrerequisites(request, permissions);
            ConfirmationValidationResult? confirmation = null;
            if (prerequisites.IsAllowed
                && prerequisites.RequiresConfirmation
                && request.Plan is not null)
            {
                confirmation = await _confirmations
                    .ConsumeAsync(request.ConfirmationToken, request.Plan, principal, cancellationToken)
                    .ConfigureAwait(false);
            }

            var evaluation = _policy.Evaluate(
                request,
                permissions,
                confirmation,
                _timeProvider.GetUtcNow());
            await RecordDecisionActivitySafeAsync(evaluation.Audit, request.CorrelationId)
                .ConfigureAwait(false);
            return evaluation.Decision;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            var denied = PlanAuthorizationDecision.Deny(
                "authorization_failed",
                "Authorization could not be completed; execution is denied.");
            await RecordFailureActivitySafeAsync(request, denied).ConfigureAwait(false);
            return denied;
        }
    }

    private async Task RecordDecisionActivitySafeAsync(
        AuthorizationAuditRecord audit,
        string? correlationId)
    {
        if (_activity is null)
        {
            return;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["planHash"] = AuthorizationSyntax.IsValidPlanHash(audit.PlanHash)
                ? audit.PlanHash
                : "invalid",
            ["allowed"] = audit.IsAllowed ? "true" : "false",
            ["reasonCode"] = AuthorizationSyntax.SanitizeCode(audit.ReasonCode, "authorization_denied"),
            ["risk"] = audit.HighestRisk.ToString(),
            ["stepCount"] = audit.StepCount.ToString(CultureInfo.InvariantCulture),
            ["requiredPermissionCount"] = audit.RequiredPermissionCount.ToString(CultureInfo.InvariantCulture),
            ["missingPermissionCount"] = audit.MissingPermissionCount.ToString(CultureInfo.InvariantCulture),
            ["confirmationRequired"] = audit.ConfirmationRequired ? "true" : "false",
            ["confirmationProvided"] = audit.ConfirmationProvided ? "true" : "false",
            ["confirmationCode"] = AuthorizationSyntax.SanitizeCode(audit.ConfirmationCode, "confirmation_not_checked"),
            ["schemaVersion"] = AuthorizationContract.CurrentSchemaVersion
        };

        try
        {
            await _activity.RecordAsync(new ActivityEventDraft(
                "authorization",
                "authorization.plan.decision",
                audit.IsAllowed ? ActivityStatus.Succeeded : ActivityStatus.Denied,
                audit.IsAllowed ? ActivitySeverity.Information : ActivitySeverity.Warning,
                Actor: AuthorizationSyntax.SanitizeActor(audit.PrincipalId, "anonymous"),
                TargetSummary: "plan authorization decision",
                Metadata: metadata,
                CorrelationId: NormalizeCorrelation(correlationId))).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Audit failures must never alter authorization decisions.
        }
    }

    private async Task RecordFailureActivitySafeAsync(
        PlanAuthorizationRequest request,
        PlanAuthorizationDecision decision)
    {
        if (_activity is null)
        {
            return;
        }

        var planHash = request.Plan is not null && AuthorizationSyntax.IsValidPlanHash(request.Plan.PlanHash)
            ? request.Plan.PlanHash
            : "invalid";
        try
        {
            await _activity.RecordAsync(new ActivityEventDraft(
                "authorization",
                "authorization.plan.decision",
                ActivityStatus.Denied,
                ActivitySeverity.Warning,
                Actor: AuthorizationSyntax.SanitizeActor(request.PrincipalId, "anonymous"),
                TargetSummary: "plan authorization decision",
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["planHash"] = planHash,
                    ["allowed"] = "false",
                    ["reasonCode"] = AuthorizationSyntax.SanitizeCode(decision.ReasonCode, "authorization_failed"),
                    ["confirmationCode"] = "confirmation_not_checked",
                    ["schemaVersion"] = AuthorizationContract.CurrentSchemaVersion
                },
                CorrelationId: NormalizeCorrelation(request.CorrelationId))).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Audit failures must never alter authorization decisions.
        }
    }

    private static string? NormalizeCorrelation(string? correlationId) =>
        string.IsNullOrWhiteSpace(correlationId) ? null : correlationId.Trim();
}