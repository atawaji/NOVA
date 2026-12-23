using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Contracts.Authorization;

/// <summary>Reversibility disclosure shown with an exact-plan confirmation preview.</summary>
public enum ConfirmationReversibility
{
    /// <summary>The operation is read-only and expected to have no persistent side effects.</summary>
    NoSideEffect,

    /// <summary>The operation may change data or state and no automatic rollback is guaranteed.</summary>
    NotGuaranteed
}

/// <summary>Outcome of validating or consuming an exact-plan confirmation token.</summary>
public enum ConfirmationValidationStatus
{
    /// <summary>The token matched the exact plan and principal, was unexpired and was consumed.</summary>
    Valid,

    /// <summary>No token was supplied.</summary>
    Missing,

    /// <summary>The token was malformed or not recognized.</summary>
    Invalid,

    /// <summary>The token expired before verification.</summary>
    Expired,

    /// <summary>The token was already consumed and cannot be replayed.</summary>
    Replayed,

    /// <summary>The token was issued for a different canonical plan hash.</summary>
    PlanMismatch,

    /// <summary>The token was issued for a different principal.</summary>
    PrincipalMismatch
}

/// <summary>Reviewable details for one step in an exact-plan confirmation preview.</summary>
/// <param name="StepId">Stable plan step identifier.</param>
/// <param name="ExecutionOrder">One-based execution order.</param>
/// <param name="CapabilityId">Capability identifier.</param>
/// <param name="CapabilityVersion">Capability version.</param>
/// <param name="DisplayName">User-facing capability display name.</param>
/// <param name="Risk">Capability risk tier.</param>
/// <param name="RequiresConfirmation">Whether the capability declares confirmation required.</param>
/// <param name="IsIdempotent">Whether repeating the step is declared harmless.</param>
/// <param name="ActionSummary">What the action is.</param>
/// <param name="TargetSummary">Target the action applies to.</param>
/// <param name="ScopeSummary">Bounded parameter/scope summary for exact review.</param>
/// <param name="ConsequencesSummary">Risk-based consequences disclosure.</param>
/// <param name="Reversibility">Whether any side effect is reversible without guarantee.</param>
public sealed record ConfirmationPreviewStep(
    string StepId,
    int ExecutionOrder,
    string CapabilityId,
    string CapabilityVersion,
    string DisplayName,
    CapabilityRiskLevel Risk,
    bool RequiresConfirmation,
    bool IsIdempotent,
    string ActionSummary,
    string TargetSummary,
    string ScopeSummary,
    string ConsequencesSummary,
    ConfirmationReversibility Reversibility);

/// <summary>
/// Deterministic review preview derived from an exact validated plan. Confirmation
/// tokens are issued only for a matching reviewed preview and are bound to its plan hash.
/// </summary>
/// <param name="SchemaVersion">Preview schema version.</param>
/// <param name="PlanHash">Canonical SHA-256 plan hash reviewed by the user.</param>
/// <param name="PrincipalId">Normalized principal the confirmation applies to.</param>
/// <param name="HighestRisk">Highest risk tier across all steps.</param>
/// <param name="RequiresConfirmation">Whether risk policy requires explicit confirmation.</param>
/// <param name="IsMultiStep">True when the plan changes more than one step (bulk scope).</param>
/// <param name="ScopeSummary">Plan-level scope disclosure including step count.</param>
/// <param name="Steps">Ordered step previews.</param>
/// <param name="Summary">Short safe confirmation summary.</param>
public sealed record ConfirmationPreview(
    string SchemaVersion,
    string PlanHash,
    string PrincipalId,
    CapabilityRiskLevel HighestRisk,
    bool RequiresConfirmation,
    bool IsMultiStep,
    string ScopeSummary,
    IReadOnlyList<ConfirmationPreviewStep> Steps,
    string Summary);

/// <summary>
/// Single-use approval grant returned once when a confirmation token is issued.
/// The token is bound to the exact plan hash, principal and expiry time.
/// </summary>
/// <param name="Token">Opaque high-entropy single-use token. Never write this to logs.</param>
/// <param name="PlanHash">Canonical hash of the reviewed plan.</param>
/// <param name="PrincipalId">Normalized principal bound to the grant.</param>
/// <param name="IssuedUtc">UTC issuance time.</param>
/// <param name="ExpiresUtc">UTC expiry time.</param>
/// <param name="Preview">Exact reviewed preview the token was issued for.</param>
public sealed record ConfirmationGrant(
    string Token,
    string PlanHash,
    string PrincipalId,
    DateTimeOffset IssuedUtc,
    DateTimeOffset ExpiresUtc,
    ConfirmationPreview Preview);

/// <summary>Result of attempting to issue an exact-plan confirmation token.</summary>
/// <param name="Succeeded">True when a grant was issued.</param>
/// <param name="Code">Stable machine-readable outcome code.</param>
/// <param name="Message">Safe explanation for display or diagnostics.</param>
/// <param name="Grant">Issued grant when successful.</param>
public sealed record ConfirmationIssueResult(
    bool Succeeded,
    string Code,
    string Message,
    ConfirmationGrant? Grant = null)
{
    /// <summary>Creates a successful issuance result.</summary>
    /// <param name="grant">Issued confirmation grant.</param>
    /// <param name="message">Safe explanation.</param>
    /// <returns>Issued result.</returns>
    public static ConfirmationIssueResult Issued(
        ConfirmationGrant grant,
        string message = "Exact-plan confirmation issued.") =>
        new(true, "confirmation_issued", message, grant);

    /// <summary>Creates a failed issuance result.</summary>
    /// <param name="code">Stable failure code.</param>
    /// <param name="message">Safe explanation.</param>
    /// <returns>Failed result.</returns>
    public static ConfirmationIssueResult Failure(string code, string message) =>
        new(false, code, message);
}

/// <summary>Result of validating or consuming a confirmation token. Failed validation never consumes a grant.</summary>
/// <param name="Status">Validation outcome.</param>
/// <param name="Code">Stable machine-readable code.</param>
/// <param name="Message">Safe explanation for display or diagnostics.</param>
public sealed record ConfirmationValidationResult(
    ConfirmationValidationStatus Status,
    string Code,
    string Message)
{
    /// <summary>True only when the token matched and was consumed successfully.</summary>
    public bool IsValid => Status == ConfirmationValidationStatus.Valid;

    /// <summary>Creates a valid result after consuming the token.</summary>
    /// <returns>Valid result.</returns>
    public static ConfirmationValidationResult Valid() =>
        new(
            ConfirmationValidationStatus.Valid,
            "confirmation_valid",
            "The confirmation token matched the exact plan and was consumed.");

    /// <summary>Creates a failed validation result.</summary>
    /// <param name="status">Failure status.</param>
    /// <param name="code">Stable failure code.</param>
    /// <param name="message">Safe explanation.</param>
    /// <returns>Failed result.</returns>
    public static ConfirmationValidationResult Failure(
        ConfirmationValidationStatus status,
        string code,
        string message) =>
        new(status, code, message);
}

/// <summary>
/// Plan-bound confirmation service: builds exact review previews and issues and
/// consumes single-use, expiring approval tokens bound to the canonical plan hash
/// and principal.
/// </summary>
public interface IConfirmationService
{
    /// <summary>Builds a deterministic exact-plan confirmation preview.</summary>
    /// <param name="plan">Validated canonical plan to review.</param>
    /// <param name="principalId">Principal requesting approval.</param>
    /// <returns>The review preview.</returns>
    ConfirmationPreview CreatePreview(ValidatedPlan plan, string principalId);

    /// <summary>Issues an expiring single-use token only for the exact reviewed preview.</summary>
    /// <param name="plan">Validated canonical plan the preview was generated from.</param>
    /// <param name="reviewedPreview">Preview the user reviewed.</param>
    /// <param name="lifetime">Optional token lifetime; defaults to five minutes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The issuance outcome.</returns>
    Task<ConfirmationIssueResult> IssueAsync(
        ValidatedPlan plan,
        ConfirmationPreview reviewedPreview,
        TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and atomically consumes a token for the exact plan and principal.
    /// Mismatched, expired, replayed or invalid tokens are denied.
    /// </summary>
    /// <param name="token">Opaque token presented for approval.</param>
    /// <param name="plan">Validated canonical plan being authorized.</param>
    /// <param name="principalId">Principal requesting authorization.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Validation outcome; valid only when consumed.</returns>
    Task<ConfirmationValidationResult> ConsumeAsync(
        string? token,
        ValidatedPlan plan,
        string principalId,
        CancellationToken cancellationToken = default);

    /// <summary>Removes expired token records and returns the number removed.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of expired records removed.</returns>
    Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default);
}
