using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Core.Execution;

namespace NOVA.Core.Authorization;

/// <summary>
/// Result of evaluating plan integrity, principal, risk and permission policy before
/// any confirmation token is consumed. It is also used as the pure policy gate.
/// </summary>
/// <param name="IsAllowed">True when prerequisites passed and only confirmation may remain.</param>
/// <param name="ReasonCode">Stable policy reason code.</param>
/// <param name="Message">Safe message for display or diagnostics.</param>
/// <param name="MissingPermissions">Sorted required permissions that are not granted.</param>
/// <param name="RequiresConfirmation">True when the plan risk policy requires exact confirmation.</param>
/// <param name="HighestRisk">Highest computed risk tier in the plan.</param>
/// <param name="StepCount">Number of validated plan steps.</param>
/// <param name="RequiredPermissionCount">Number of distinct required permissions.</param>
/// <param name="RequiredPermissions">Sorted distinct required permissions.</param>
public sealed record PolicyPrerequisiteResult(
    bool IsAllowed,
    string ReasonCode,
    string Message,
    IReadOnlyList<string> MissingPermissions,
    bool RequiresConfirmation,
    CapabilityRiskLevel HighestRisk,
    int StepCount,
    int RequiredPermissionCount,
    IReadOnlyList<string> RequiredPermissions);

/// <summary>
/// Deterministic deny-by-default authorization policy engine. It validates plan
/// integrity, rejects restricted/privilege-bearing operations and elevation context,
/// requires explicit stored permission grants for every declared permission, and
/// requires a valid, consumed exact-plan confirmation for every non-read-only plan.
/// Policy evaluation is pure; token consumption happens in the authorizer only after
/// prerequisites pass so a missing permission cannot burn a valid approval token.
/// </summary>
public sealed class PlanPolicyEngine
{
    /// <summary>Evaluates all authorization gates that precede confirmation consumption.</summary>
    /// <param name="request">Authorization request for the exact canonical plan.</param>
    /// <param name="permissions">Fresh fail-closed permission snapshot for the principal.</param>
    /// <returns>The prerequisite policy result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public PolicyPrerequisiteResult EvaluatePrerequisites(
        PlanAuthorizationRequest request,
        PermissionSnapshot? permissions)
    {
        ArgumentNullException.ThrowIfNull(request);
        var plan = request.Plan;
        if (plan is null)
        {
            return Deny("plan_invalid", "A validated plan is required for authorization.", []);
        }

        var steps = plan.Steps ?? Array.Empty<ValidatedPlanStep>();
        if (steps.Count == 0
            || steps.Count > PlanContract.MaxPlanSteps
            || steps.Any(step => step is null || step.Descriptor is null))
        {
            return Deny(
                "plan_invalid",
                "The plan is empty, oversized or contains an invalid step.",
                [],
                steps.Count);
        }

        if (!string.Equals(plan.SchemaVersion, PlanContract.CurrentSchemaVersion, StringComparison.Ordinal))
        {
            return Deny(
                "plan_schema_unsupported",
                "The plan schema version is not supported.",
                [],
                steps.Count);
        }

        if (!AuthorizationSyntax.IsValidPlanHash(plan.PlanHash))
        {
            return Deny(
                "plan_hash_invalid",
                "The plan does not carry a valid canonical plan hash.",
                [],
                steps.Count);
        }

        try
        {
            foreach (var step in steps)
            {
                if (!AuthorizationSyntax.IsValidPlanHash(step.DefinitionHash)
                    || !string.Equals(
                        step.DefinitionHash,
                        PlanCanonicalizer.ComputeDefinitionHash(step.Descriptor),
                        StringComparison.Ordinal))
                {
                    return Deny(
                        "plan_definition_changed",
                        "A capability definition no longer matches its validated snapshot.",
                        [],
                        steps.Count);
                }
            }

            if (!string.Equals(
                plan.PlanHash,
                PlanCanonicalizer.ComputePlanHash(plan.SchemaVersion, steps),
                StringComparison.Ordinal))
            {
                return Deny(
                    "plan_hash_mismatch",
                    "The plan contents no longer match the canonical plan hash reviewed for authorization.",
                    [],
                    steps.Count);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Deny(
                "plan_invalid",
                "The plan could not be canonicalized and is denied by default.",
                [],
                steps.Count);
        }

        var highestRisk = CapabilityRiskLevel.ReadOnly;
        foreach (var step in steps)
        {
            var risk = step.Descriptor.Risk;
            if (!Enum.IsDefined(risk))
            {
                return Deny(
                    "risk_unknown",
                    "The plan contains an unknown risk classification and is denied by default.",
                    [],
                    steps.Count,
                    risk);
            }

            if (risk == CapabilityRiskLevel.Restricted)
            {
                return Deny(
                    "risk_restricted",
                    "Restricted operations are denied by policy.",
                    [],
                    steps.Count,
                    risk);
            }

            if (RiskRank(risk) > RiskRank(highestRisk))
            {
                highestRisk = risk;
            }
        }

        var requiresConfirmation = AuthorizationSyntax.RequiresConfirmation(plan);
        var required = (plan.RequiredPermissions ?? Array.Empty<string>())
            .Concat(steps.SelectMany(step =>
                step.Descriptor.RequiredPermissions ?? Array.Empty<string>()))
            .Where(permission => permission is not null)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();
        if (required.Any(permission => !AuthorizationSyntax.IsValidPermission(permission)))
        {
            return Deny(
                "permission_invalid",
                "The plan declares an invalid permission identifier and is denied by default.",
                [],
                steps.Count,
                highestRisk);
        }

        if (required.Any(AuthorizationSyntax.IsPrivilegedPermission))
        {
            return Deny(
                "privilege_not_allowed",
                "Elevation, administrative and credential permissions are not permitted.",
                [],
                steps.Count,
                highestRisk);
        }

        var principal = AuthorizationSyntax.NormalizePrincipal(request.PrincipalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            var code = principal.Length == 0 ? "principal_required" : "principal_invalid";
            var message = principal.Length == 0
                ? "A valid principal is required for authorization."
                : "The principal identifier is not valid.";
            return Deny(code, message, [], steps.Count, highestRisk, requiresConfirmation, required);
        }

        if (AuthorizationSyntax.ContainsElevationContext(request.Context))
        {
            return Deny(
                "elevation_not_allowed",
                "Elevated or privileged authorization context is not permitted.",
                [],
                steps.Count,
                highestRisk);
        }

        if (permissions is null || !permissions.LoadSucceeded)
        {
            return Deny(
                "permission_store_unavailable",
                "Permission grants could not be verified; authorization is denied by default.",
                required,
                steps.Count,
                highestRisk,
                requiresConfirmation,
                required);
        }

        if (!string.Equals(
            permissions.PrincipalId,
            principal,
            StringComparison.Ordinal))
        {
            return Deny(
                "permission_store_unavailable",
                "Permission grants do not match the requesting principal; authorization is denied by default.",
                required,
                steps.Count,
                highestRisk,
                requiresConfirmation,
                required);
        }

        var missing = required
            .Where(permission => !permissions.HasPermission(permission))
            .ToArray();
        if (missing.Length > 0)
        {
            return new PolicyPrerequisiteResult(
                false,
                "permission_missing",
                "One or more required permissions are not granted; authorization is denied.",
                missing,
                requiresConfirmation,
                highestRisk,
                steps.Count,
                required.Length,
                required);
        }

        return new PolicyPrerequisiteResult(
            true,
            "policy_prerequisites_passed",
            "Policy prerequisites passed.",
            Array.Empty<string>(),
            requiresConfirmation,
            highestRisk,
            steps.Count,
            required.Length,
            required);
    }

    /// <summary>
    /// Evaluates the complete policy including exact-plan confirmation and returns the
    /// typed decision plus privacy-safe audit record.
    /// </summary>
    /// <param name="request">Authorization request for the exact canonical plan.</param>
    /// <param name="permissions">Fresh fail-closed permission snapshot for the principal.</param>
    /// <param name="confirmation">Consumed confirmation validation result when confirmation is required.</param>
    /// <param name="decidedUtc">UTC timestamp of the decision.</param>
    /// <returns>The decision and privacy-safe audit record.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public PlanPolicyEvaluation Evaluate(
        PlanAuthorizationRequest request,
        PermissionSnapshot? permissions,
        ConfirmationValidationResult? confirmation,
        DateTimeOffset decidedUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        var prerequisites = EvaluatePrerequisites(request, permissions);
        var provided = !string.IsNullOrWhiteSpace(request.ConfirmationToken);
        PlanAuthorizationDecision decision;
        string confirmationCode;

        if (!prerequisites.IsAllowed)
        {
            decision = PlanAuthorizationDecision.Deny(
                prerequisites.ReasonCode,
                prerequisites.Message,
                prerequisites.MissingPermissions);
            confirmationCode = prerequisites.RequiresConfirmation
                ? "confirmation_not_checked"
                : "not_required";
        }
        else if (!prerequisites.RequiresConfirmation)
        {
            decision = PlanAuthorizationDecision.Allow(
                "authorized",
                "The exact plan is authorized to execute.");
            confirmationCode = "not_required";
        }
        else if (confirmation is null)
        {
            decision = PlanAuthorizationDecision.Deny(
                "confirmation_required",
                "Exact-plan confirmation is required before this plan can execute.");
            confirmationCode = "confirmation_required";
        }
        else if (!confirmation.IsValid)
        {
            var (reasonCode, fallbackMessage) = confirmation.Status switch
            {
                ConfirmationValidationStatus.Missing => (
                    "confirmation_required",
                    "Exact-plan confirmation is required before this plan can execute."),
                ConfirmationValidationStatus.Expired => (
                    "confirmation_expired",
                    "The confirmation token has expired; review and approve the exact plan again."),
                ConfirmationValidationStatus.Replayed => (
                    "confirmation_replayed",
                    "The confirmation token was already used and cannot be replayed."),
                ConfirmationValidationStatus.PlanMismatch => (
                    "confirmation_plan_mismatch",
                    "The confirmation token was issued for a different exact plan."),
                ConfirmationValidationStatus.PrincipalMismatch => (
                    "confirmation_principal_mismatch",
                    "The confirmation token was issued for a different principal."),
                _ => (
                    "confirmation_invalid",
                    "The confirmation token is invalid.")
            };
            decision = PlanAuthorizationDecision.Deny(
                reasonCode,
                AuthorizationSyntax.SanitizeMessage(confirmation.Message, fallbackMessage));
            confirmationCode = reasonCode;
        }
        else
        {
            decision = PlanAuthorizationDecision.Allow(
                "authorized",
                "The exact plan is authorized to execute and confirmation was consumed.");
            confirmationCode = "confirmation_valid";
        }

        var plan = request.Plan;
        var principal = AuthorizationSyntax.NormalizePrincipal(request.PrincipalId);
        var audit = new AuthorizationAuditRecord(
            plan is not null && AuthorizationSyntax.IsValidPlanHash(plan.PlanHash)
                ? plan.PlanHash
                : string.Empty,
            AuthorizationSyntax.IsValidPrincipal(principal) ? principal : string.Empty,
            decision.IsAllowed,
            decision.ReasonCode,
            prerequisites.HighestRisk,
            prerequisites.StepCount,
            prerequisites.RequiredPermissionCount,
            decision.MissingPermissions?.Count ?? 0,
            prerequisites.RequiresConfirmation,
            provided,
            confirmationCode,
            decidedUtc.ToUniversalTime());
        return new PlanPolicyEvaluation(decision, audit);
    }

    private static PolicyPrerequisiteResult Deny(
        string reasonCode,
        string message,
        IReadOnlyList<string> missingPermissions,
        int stepCount = 0,
        CapabilityRiskLevel highestRisk = CapabilityRiskLevel.ReadOnly,
        bool requiresConfirmation = false,
        IReadOnlyList<string>? requiredPermissions = null) =>
        new(
            false,
            reasonCode,
            message,
            missingPermissions,
            requiresConfirmation,
            highestRisk,
            stepCount,
            requiredPermissions?.Count ?? 0,
            requiredPermissions ?? Array.Empty<string>());

    private static int RiskRank(CapabilityRiskLevel risk) => risk switch
    {
        CapabilityRiskLevel.ReadOnly => 0,
        CapabilityRiskLevel.LowImpactWrite => 1,
        CapabilityRiskLevel.Moderate => 2,
        CapabilityRiskLevel.HighImpact => 3,
        CapabilityRiskLevel.Restricted => 4,
        _ => int.MaxValue
    };
}