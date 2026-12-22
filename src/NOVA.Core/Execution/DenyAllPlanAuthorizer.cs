using NOVA.Contracts.Execution;

namespace NOVA.Core.Execution;

/// <summary>
/// Fail-closed default plan authorizer. Until the production authorization policy,
/// confirmations and policy store are delivered by F07, every plan is denied.
/// </summary>
public sealed class DenyAllPlanAuthorizer : IPlanAuthorizer
{
    /// <summary>Reason code returned for every denied plan.</summary>
    public const string ReasonCode = "authorization_policy_unavailable";

    /// <inheritdoc />
    public Task<PlanAuthorizationDecision> AuthorizeAsync(
        PlanAuthorizationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(PlanAuthorizationDecision.Deny(
            ReasonCode,
            "Plan authorization policy is not configured; execution is denied by default."));
    }
}
