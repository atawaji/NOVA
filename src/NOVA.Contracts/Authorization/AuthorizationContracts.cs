using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Contracts.Authorization;

/// <summary>
/// Version constants and safety limits for plan authorization, permission grants
/// and exact-plan confirmation tokens.
/// </summary>
public static class AuthorizationContract
{
    /// <summary>Schema version stamped on permission snapshots and confirmation previews.</summary>
    public const string CurrentSchemaVersion = "1";

    /// <summary>Maximum character length of a normalized principal identifier.</summary>
    public const int MaxPrincipalIdLength = 128;

    /// <summary>Maximum character length of a validated permission identifier.</summary>
    public const int MaxPermissionLength = 100;

    /// <summary>Maximum character length of an opaque confirmation token accepted by the service.</summary>
    public const int MaxConfirmationTokenLength = 256;

    /// <summary>Minimum lifetime accepted for an issued confirmation token, in seconds.</summary>
    public const int MinConfirmationLifetimeSeconds = 30;

    /// <summary>Default lifetime of an issued confirmation token, in seconds.</summary>
    public const int DefaultConfirmationLifetimeSeconds = 300;

    /// <summary>Maximum lifetime accepted for an issued confirmation token, in seconds.</summary>
    public const int MaxConfirmationLifetimeSeconds = 900;

    /// <summary>
    /// Maximum number of confirmation token records retained in memory. Consumed
    /// records remain until expiry so replay is reported separately from unknown tokens.
    /// </summary>
    public const int MaxActiveConfirmations = 256;

    /// <summary>Maximum character length of a generated confirmation preview text field.</summary>
    public const int MaxPreviewTextLength = 400;
}

/// <summary>
/// Privacy-safe audit record produced for one authorization policy evaluation.
/// It never contains raw parameter values, confirmation tokens or exception text.
/// </summary>
/// <param name="PlanHash">Canonical hash of the evaluated plan.</param>
/// <param name="PrincipalId">Normalized requesting principal identifier, or empty when invalid.</param>
/// <param name="IsAllowed">True only when policy allowed the exact plan.</param>
/// <param name="ReasonCode">Stable machine-readable policy reason code.</param>
/// <param name="HighestRisk">Highest declared risk tier in the evaluated plan.</param>
/// <param name="StepCount">Number of steps in the evaluated plan.</param>
/// <param name="RequiredPermissionCount">Number of distinct required permissions.</param>
/// <param name="MissingPermissionCount">Number of missing permission grants when denied.</param>
/// <param name="ConfirmationRequired">True when policy required exact-plan confirmation.</param>
/// <param name="ConfirmationProvided">True when a non-empty confirmation token was supplied.</param>
/// <param name="ConfirmationCode">Stable confirmation outcome code, for example <c>confirmation_valid</c>.</param>
/// <param name="DecidedUtc">UTC timestamp when the policy decision was made.</param>
public sealed record AuthorizationAuditRecord(
    string PlanHash,
    string PrincipalId,
    bool IsAllowed,
    string ReasonCode,
    CapabilityRiskLevel HighestRisk,
    int StepCount,
    int RequiredPermissionCount,
    int MissingPermissionCount,
    bool ConfirmationRequired,
    bool ConfirmationProvided,
    string ConfirmationCode,
    DateTimeOffset DecidedUtc);

/// <summary>
/// Result of evaluating policy for one plan request: the decision returned to the
/// executor plus the privacy-safe audit record written to activity storage.
/// </summary>
/// <param name="Decision">Authorization decision for the exact plan.</param>
/// <param name="Audit">Audit record describing the decision.</param>
public sealed record PlanPolicyEvaluation(
    PlanAuthorizationDecision Decision,
    AuthorizationAuditRecord Audit);
