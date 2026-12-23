namespace NOVA.Contracts.Execution;

/// <summary>
/// Request sent to the plan authorization port. Authorization decisions are bound to
/// the exact canonical plan and are always required before any step may execute.
/// Production policy, permission storage and exact-plan confirmations are supplied
/// by the F07 authorizer; the F06 deny-by-default gate remains the fail-closed default.
/// </summary>
/// <param name="Plan">Canonical validated plan.</param>
/// <param name="PrincipalId">Principal requesting execution.</param>
/// <param name="CorrelationId">Audit correlation identifier, when available.</param>
/// <param name="ConfirmationToken">Optional opaque confirmation token when required.</param>
/// <param name="Context">Optional additional non-secret authorization context.</param>
public sealed record PlanAuthorizationRequest(
    ValidatedPlan Plan,
    string PrincipalId,
    string? CorrelationId = null,
    string? ConfirmationToken = null,
    IReadOnlyDictionary<string, string>? Context = null);

/// <summary>Typed decision returned by the plan authorization port.</summary>
public sealed record PlanAuthorizationDecision
{
    /// <summary>True only when the exact plan is authorized to execute.</summary>
    public required bool IsAllowed { get; init; }

    /// <summary>Stable machine-readable policy reason code.</summary>
    public required string ReasonCode { get; init; }

    /// <summary>Safe explanation for display or diagnostics.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Permissions the principal was missing when denied, if applicable.</summary>
    public IReadOnlyList<string> MissingPermissions { get; init; } = Array.Empty<string>();

    /// <summary>Creates an authorization grant.</summary>
    /// <param name="reasonCode">Stable reason code.</param>
    /// <param name="message">Optional safe explanation.</param>
    /// <returns>An allowing decision.</returns>
    public static PlanAuthorizationDecision Allow(
        string reasonCode = "authorized",
        string? message = null) =>
        new()
        {
            IsAllowed = true,
            ReasonCode = reasonCode,
            Message = message ?? "The plan is authorized to execute."
        };

    /// <summary>Creates an authorization denial.</summary>
    /// <param name="reasonCode">Stable reason code.</param>
    /// <param name="message">Optional safe explanation.</param>
    /// <param name="missingPermissions">Optional missing permission list.</param>
    /// <returns>A denying decision.</returns>
    public static PlanAuthorizationDecision Deny(
        string reasonCode,
        string? message = null,
        IReadOnlyList<string>? missingPermissions = null) =>
        new()
        {
            IsAllowed = false,
            ReasonCode = reasonCode,
            Message = message ?? "The plan is not authorized to execute.",
            MissingPermissions = missingPermissions ?? Array.Empty<string>()
        };
}

/// <summary>
/// Authorization gate for validated plans. The production authorizer validates
/// permissions, risk policy and exact-plan confirmation; the executor fails closed
/// when no authorizer is configured or when authorization throws.
/// </summary>
public interface IPlanAuthorizer
{
    /// <summary>Decides whether the exact validated plan may execute.</summary>
    /// <param name="request">Authorization request containing the canonical plan.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The authorization decision.</returns>
    Task<PlanAuthorizationDecision> AuthorizeAsync(
        PlanAuthorizationRequest request,
        CancellationToken cancellationToken = default);
}
