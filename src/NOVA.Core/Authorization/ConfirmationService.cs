using NOVA.Core.Activity;
using NOVA.Core.Execution;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Core.Authorization;

/// <summary>
/// In-memory exact-plan confirmation service. It builds deterministic review previews
/// and issues opaque, high-entropy, single-use tokens bound to one canonical plan hash,
/// one principal and a bounded expiry. Only token hashes are retained in memory. A
/// token is consumed atomically only when the plan, principal, unreplayed and unexpired
/// checks all pass; changed parameters or steps change the canonical plan hash and
/// invalidate earlier approvals. Issued tokens are never written to activity logs.
/// </summary>
public sealed class ConfirmationService : IConfirmationService
{
    private static readonly string[] TargetParameterKeys =
    [
        "target",
        "path",
        "file",
        "filepath",
        "name",
        "app",
        "application",
        "recipient",
        "address",
        "destination",
        "source",
        "query"
    ];

    private readonly Dictionary<string, StoredConfirmation> _tokens = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private readonly TimeProvider _timeProvider;
    private readonly IActivityService? _activity;

    /// <summary>Creates a confirmation service.</summary>
    /// <param name="timeProvider">Optional clock used for issuance and expiry checks.</param>
    /// <param name="activity">Optional activity service for privacy-safe confirmation audit events.</param>
    public ConfirmationService(TimeProvider? timeProvider = null, IActivityService? activity = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _activity = activity;
    }

    /// <summary>Number of unconsumed, unexpired confirmation tokens currently retained.</summary>
    internal int ActiveTokenCount
    {
        get
        {
            var now = _timeProvider.GetUtcNow();
            lock (_sync)
            {
                return _tokens.Count(pair => !pair.Value.Consumed && pair.Value.ExpiresUtc > now);
            }
        }
    }

    /// <inheritdoc />
    public ConfirmationPreview CreatePreview(ValidatedPlan plan, string principalId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var principal = AuthorizationSyntax.NormalizePrincipal(principalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            throw new ArgumentException("A valid principal identifier is required.", nameof(principalId));
        }

        if (!IsCanonicalPlan(plan))
        {
            throw new ArgumentException(
                "The validated plan does not match its canonical schema version and hash.",
                nameof(plan));
        }

        var sourceSteps = plan.Steps ?? Array.Empty<ValidatedPlanStep>();
        var orderedSteps = sourceSteps
            .OrderBy(step => step.ExecutionOrder)
            .ToArray();
        var highestRisk = ComputeHighestRisk(orderedSteps);
        var previewSteps = new ConfirmationPreviewStep[orderedSteps.Length];
        for (var index = 0; index < orderedSteps.Length; index++)
        {
            var step = orderedSteps[index];
            var descriptor = step.Descriptor;
            var reversibility = descriptor.Risk == CapabilityRiskLevel.ReadOnly
                ? ConfirmationReversibility.NoSideEffect
                : ConfirmationReversibility.NotGuaranteed;
            var consequences = AuthorizationSyntax.FormatConsequences(descriptor.Risk);
            if (!descriptor.IsIdempotent)
            {
                consequences += " Repeating the operation may duplicate side effects.";
            }

            previewSteps[index] = new ConfirmationPreviewStep(
                step.StepId,
                step.ExecutionOrder,
                descriptor.Id,
                descriptor.Version,
                Safe(descriptor.DisplayName, descriptor.Id),
                descriptor.Risk,
                descriptor.RequiresConfirmation || descriptor.Risk != CapabilityRiskLevel.ReadOnly,
                descriptor.IsIdempotent,
                AuthorizationSyntax.SafePreviewText(
                    $"{Safe(descriptor.DisplayName, descriptor.Id)} ({descriptor.Id} v{descriptor.Version})",
                    descriptor.Id,
                    AuthorizationContract.MaxPreviewTextLength),
                BuildTargetSummary(step.Parameters),
                BuildScopeSummary(step),
                AuthorizationSyntax.SafePreviewText(
                    consequences,
                    AuthorizationSyntax.FormatConsequences(descriptor.Risk),
                    AuthorizationContract.MaxPreviewTextLength),
                reversibility);
        }

        var isMultiStep = previewSteps.Length > 1;
        var riskLabel = FormatRisk(highestRisk);
        var planScope = isMultiStep
            ? $"Multi-step bulk scope: {previewSteps.Length.ToString(CultureInfo.InvariantCulture)} steps are confirmed together; highest risk {riskLabel}; exact to plan hash {plan.PlanHash}."
            : $"Single-step scope: one declared action; highest risk {riskLabel}; exact to plan hash {plan.PlanHash}.";
        var requiresConfirmation = AuthorizationSyntax.RequiresConfirmation(plan);
        var summary = requiresConfirmation
            ? $"Review exact operation {plan.PlanHash}: {previewSteps.Length.ToString(CultureInfo.InvariantCulture)} step(s), risk {riskLabel}. Confirmation applies only to this exact reviewed plan."
            : $"Read-only plan {plan.PlanHash}: {previewSteps.Length.ToString(CultureInfo.InvariantCulture)} step(s), risk {riskLabel}. No confirmation is required.";

        return new ConfirmationPreview(
            AuthorizationContract.CurrentSchemaVersion,
            plan.PlanHash,
            principal,
            highestRisk,
            requiresConfirmation,
            isMultiStep,
            AuthorizationSyntax.SafePreviewText(
                planScope,
                "Plan scope is exact to the reviewed plan hash.",
                AuthorizationContract.MaxPreviewTextLength),
            previewSteps,
            AuthorizationSyntax.SafePreviewText(
                summary,
                "Review the exact validated plan before approval.",
                AuthorizationContract.MaxPreviewTextLength));
    }

    /// <inheritdoc />
    public async Task<ConfirmationIssueResult> IssueAsync(
        ValidatedPlan plan,
        ConfirmationPreview reviewedPreview,
        TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCanonicalPlan(plan))
        {
            return await CompleteIssueFailureAsync(
                Failure("plan_invalid", "A valid canonical plan is required to issue confirmation."),
                plan,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        if (reviewedPreview is null)
        {
            return await CompleteIssueFailureAsync(
                Failure("confirmation_preview_invalid", "An exact reviewed confirmation preview is required."),
                plan,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        var principal = AuthorizationSyntax.NormalizePrincipal(reviewedPreview.PrincipalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            return await CompleteIssueFailureAsync(
                Failure("principal_invalid", "A valid principal identifier is required to issue confirmation."),
                plan,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        var effectiveLifetime = lifetime
            ?? TimeSpan.FromSeconds(AuthorizationContract.DefaultConfirmationLifetimeSeconds);
        if (effectiveLifetime < TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds)
            || effectiveLifetime > TimeSpan.FromSeconds(AuthorizationContract.MaxConfirmationLifetimeSeconds))
        {
            return await CompleteIssueFailureAsync(
                Failure(
                    "confirmation_lifetime_invalid",
                    "Confirmation lifetime must be between 30 and 900 seconds."),
                plan,
                principal,
                cancellationToken).ConfigureAwait(false);
        }

        ConfirmationPreview expected;
        try
        {
            expected = CreatePreview(plan, principal);
        }
        catch (ArgumentException)
        {
            return await CompleteIssueFailureAsync(
                Failure("plan_invalid", "The validated plan cannot produce a confirmation preview."),
                plan,
                principal,
                cancellationToken).ConfigureAwait(false);
        }

        if (!PreviewMatches(expected, reviewedPreview))
        {
            return await CompleteIssueFailureAsync(
                Failure(
                    "confirmation_preview_mismatch",
                    "The reviewed preview does not match the exact validated plan; review the plan again."),
                plan,
                principal,
                cancellationToken).ConfigureAwait(false);
        }

        if (!expected.RequiresConfirmation)
        {
            return await CompleteIssueFailureAsync(
                Failure(
                    "confirmation_not_required",
                    "This read-only plan does not require explicit confirmation."),
                plan,
                principal,
                cancellationToken).ConfigureAwait(false);
        }

        var now = _timeProvider.GetUtcNow();
        var expires = now.Add(effectiveLifetime);
        ConfirmationGrant? grant = null;
        ConfirmationIssueResult result;
        lock (_sync)
        {
            RemoveExpiredLocked(now);
            if (_tokens.Count >= AuthorizationContract.MaxActiveConfirmations)
            {
                result = Failure(
                    "confirmation_capacity_exceeded",
                    "Too many active confirmation approvals are pending; wait for existing approvals to expire.");
            }
            else
            {
                string? token = null;
                string? hash = null;
                for (var attempt = 0; attempt < 8; attempt++)
                {
                    var candidate = CreateToken();
                    var candidateHash = HashToken(candidate);
                    if (!_tokens.ContainsKey(candidateHash))
                    {
                        token = candidate;
                        hash = candidateHash;
                        break;
                    }
                }

                if (token is null || hash is null)
                {
                    result = Failure(
                        "confirmation_token_unavailable",
                        "A unique confirmation token could not be generated; try again.");
                }
                else
                {
                    _tokens.Add(hash, new StoredConfirmation(plan.PlanHash, principal, now, expires, Consumed: false));
                    grant = new ConfirmationGrant(
                        token,
                        plan.PlanHash,
                        principal,
                        now,
                        expires,
                        expected);
                    result = ConfirmationIssueResult.Issued(grant);
                }
            }
        }

        await RecordActivitySafeAsync(
            "authorization.confirmation.issue",
            result.Succeeded,
            result.Code,
            plan.PlanHash,
            principal,
            expiresUtc: result.Succeeded ? expires : null).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async Task<ConfirmationValidationResult> ConsumeAsync(
        string? token,
        ValidatedPlan plan,
        string principalId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = AuthorizationSyntax.NormalizePrincipal(principalId);
        var planHash = IsCanonicalPlan(plan) && plan is not null
            ? plan.PlanHash
            : string.Empty;

        ConfirmationValidationResult result;
        if (plan is null || planHash.Length == 0)
        {
            result = ConfirmationValidationResult.Failure(
                ConfirmationValidationStatus.Invalid,
                "confirmation_plan_invalid",
                "A valid canonical plan is required for confirmation validation.");
        }
        else if (string.IsNullOrWhiteSpace(token))
        {
            result = ConfirmationValidationResult.Failure(
                ConfirmationValidationStatus.Missing,
                "confirmation_required",
                "Exact-plan confirmation is required before this plan can execute.");
        }
        else if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            result = ConfirmationValidationResult.Failure(
                ConfirmationValidationStatus.PrincipalMismatch,
                "confirmation_principal_mismatch",
                "A valid principal is required to validate confirmation.");
        }
        else if (!AuthorizationSyntax.IsValidTokenSyntax(token))
        {
            result = ConfirmationValidationResult.Failure(
                ConfirmationValidationStatus.Invalid,
                "confirmation_invalid",
                "The confirmation token is invalid.");
        }
        else
        {
            var now = _timeProvider.GetUtcNow();
            var hash = HashToken(token);
            lock (_sync)
            {
                if (!_tokens.TryGetValue(hash, out var record))
                {
                    result = ConfirmationValidationResult.Failure(
                        ConfirmationValidationStatus.Invalid,
                        "confirmation_unknown",
                        "The confirmation token is not recognized.");
                }
                else if (!string.Equals(record.PlanHash, planHash, StringComparison.Ordinal))
                {
                    result = ConfirmationValidationResult.Failure(
                        ConfirmationValidationStatus.PlanMismatch,
                        "confirmation_plan_mismatch",
                        "The confirmation token was issued for a different exact plan.");
                }
                else if (!string.Equals(record.PrincipalId, principal, StringComparison.Ordinal))
                {
                    result = ConfirmationValidationResult.Failure(
                        ConfirmationValidationStatus.PrincipalMismatch,
                        "confirmation_principal_mismatch",
                        "The confirmation token was issued for a different principal.");
                }
                else if (record.Consumed)
                {
                    result = ConfirmationValidationResult.Failure(
                        ConfirmationValidationStatus.Replayed,
                        "confirmation_replayed",
                        "The confirmation token was already used and cannot be replayed.");
                }
                else if (record.ExpiresUtc <= now)
                {
                    result = ConfirmationValidationResult.Failure(
                        ConfirmationValidationStatus.Expired,
                        "confirmation_expired",
                        "The confirmation token has expired; review and approve the exact plan again.");
                }
                else
                {
                    _tokens[hash] = record with { Consumed = true };
                    result = ConfirmationValidationResult.Valid();
                }
            }
        }

        await RecordActivitySafeAsync(
            "authorization.confirmation.validate",
            result.IsValid,
            result.Code,
            planHash,
            principal).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();
        lock (_sync)
        {
            return Task.FromResult(RemoveExpiredLocked(now));
        }
    }

    private int RemoveExpiredLocked(DateTimeOffset now)
    {
        var expired = _tokens
            .Where(pair => pair.Value.ExpiresUtc <= now)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in expired)
        {
            _tokens.Remove(key);
        }

        return expired.Length;
    }

    private async Task<ConfirmationIssueResult> CompleteIssueFailureAsync(
        ConfirmationIssueResult failure,
        ValidatedPlan? plan,
        string? principal,
        CancellationToken cancellationToken)
    {
        if (plan is not null && cancellationToken.IsCancellationRequested)
        {
            // Preserve cancellation only before any state was mutated; issuance failure is stateless.
            cancellationToken.ThrowIfCancellationRequested();
        }

        await RecordActivitySafeAsync(
            "authorization.confirmation.issue",
            succeeded: false,
            failure.Code,
            plan?.PlanHash,
            principal).ConfigureAwait(false);
        return failure;
    }

    private async Task RecordActivitySafeAsync(
        string action,
        bool succeeded,
        string code,
        string? planHash,
        string? principal,
        DateTimeOffset? expiresUtc = null)
    {
        if (_activity is null)
        {
            return;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["code"] = AuthorizationSyntax.SanitizeCode(code, "confirmation_failed"),
            ["succeeded"] = succeeded ? "true" : "false"
        };
        if (AuthorizationSyntax.IsValidPlanHash(planHash))
        {
            metadata["planHash"] = planHash!;
        }

        if (expiresUtc is not null)
        {
            metadata["expiresUtc"] = expiresUtc.Value.ToUniversalTime()
                .ToString("O", CultureInfo.InvariantCulture);
        }

        try
        {
            await _activity.RecordAsync(new ActivityEventDraft(
                "authorization",
                action,
                succeeded ? ActivityStatus.Succeeded : ActivityStatus.Denied,
                succeeded ? ActivitySeverity.Information : ActivitySeverity.Warning,
                Actor: AuthorizationSyntax.SanitizeActor(principal, "anonymous"),
                TargetSummary: "plan confirmation",
                Metadata: metadata)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Audit failures must never alter confirmation decisions or token state.
        }
    }

    private static bool IsCanonicalPlan(ValidatedPlan? plan)
    {
        if (plan is null
            || plan.Steps is null
            || plan.Steps.Count == 0
            || plan.Steps.Count > PlanContract.MaxPlanSteps
            || !string.Equals(plan.SchemaVersion, PlanContract.CurrentSchemaVersion, StringComparison.Ordinal)
            || !AuthorizationSyntax.IsValidPlanHash(plan.PlanHash))
        {
            return false;
        }

        try
        {
            foreach (var step in plan.Steps)
            {
                if (step is null
                    || step.Descriptor is null
                    || !AuthorizationSyntax.IsValidPlanHash(step.DefinitionHash)
                    || !string.Equals(
                        step.DefinitionHash,
                        PlanCanonicalizer.ComputeDefinitionHash(step.Descriptor),
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return string.Equals(
                plan.PlanHash,
                PlanCanonicalizer.ComputePlanHash(plan.SchemaVersion, plan.Steps),
                StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static ConfirmationIssueResult Failure(string code, string message) =>
        ConfirmationIssueResult.Failure(code, message);

    private static string CreateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string BuildTargetSummary(IReadOnlyDictionary<string, PlanParameterValue>? parameters)
    {
        if (parameters is null || parameters.Count == 0)
        {
            return "No explicit target parameter; action is bounded to the capability declaration.";
        }

        var targets = parameters
            .Where(pair => TargetParameterKeys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={AuthorizationSyntax.FormatParameterValue(pair.Value)}")
            .ToArray();
        if (targets.Length == 0)
        {
            return "No explicit target parameter; action is bounded to the capability declaration.";
        }

        return AuthorizationSyntax.SafePreviewText(
            $"Target {string.Join("; ", targets)}",
            "Target not separately declared.",
            AuthorizationContract.MaxPreviewTextLength);
    }

    private static string BuildScopeSummary(ValidatedPlanStep step)
    {
        var parameters = step.Parameters ?? new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        var parameterText = parameters.Count == 0
            ? "none"
            : string.Join(
                ", ",
                parameters
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={AuthorizationSyntax.FormatParameterValue(pair.Value)}"));
        var dependencies = step.DependsOn is null || step.DependsOn.Count == 0
            ? "none"
            : string.Join(", ", step.DependsOn);
        return AuthorizationSyntax.SafePreviewText(
            $"Parameters: {parameterText}; depends on: {dependencies}",
            "Scope parameters unavailable.",
            AuthorizationContract.MaxPreviewTextLength);
    }

    private static CapabilityRiskLevel ComputeHighestRisk(IReadOnlyList<ValidatedPlanStep> steps)
    {
        var highest = CapabilityRiskLevel.ReadOnly;
        foreach (var step in steps)
        {
            if (RiskRank(step.Descriptor.Risk) > RiskRank(highest))
            {
                highest = step.Descriptor.Risk;
            }
        }

        return highest;
    }

    private static int RiskRank(CapabilityRiskLevel risk) => risk switch
    {
        CapabilityRiskLevel.ReadOnly => 0,
        CapabilityRiskLevel.LowImpactWrite => 1,
        CapabilityRiskLevel.Moderate => 2,
        CapabilityRiskLevel.HighImpact => 3,
        CapabilityRiskLevel.Restricted => 4,
        _ => int.MaxValue
    };

    private static string FormatRisk(CapabilityRiskLevel risk) => risk switch
    {
        CapabilityRiskLevel.ReadOnly => "ReadOnly",
        CapabilityRiskLevel.LowImpactWrite => "LowImpactWrite",
        CapabilityRiskLevel.Moderate => "Moderate",
        CapabilityRiskLevel.HighImpact => "HighImpact",
        CapabilityRiskLevel.Restricted => "Restricted",
        _ => "Unknown"
    };

    private static string Safe(string? value, string fallback) =>
        AuthorizationSyntax.SafePreviewText(
            value,
            fallback,
            AuthorizationContract.MaxPreviewTextLength);

    private static bool PreviewMatches(ConfirmationPreview expected, ConfirmationPreview reviewed)
    {
        if (!string.Equals(expected.SchemaVersion, reviewed.SchemaVersion, StringComparison.Ordinal)
            || !string.Equals(expected.PlanHash, reviewed.PlanHash, StringComparison.Ordinal)
            || !string.Equals(expected.PrincipalId, reviewed.PrincipalId, StringComparison.Ordinal)
            || expected.HighestRisk != reviewed.HighestRisk
            || expected.RequiresConfirmation != reviewed.RequiresConfirmation
            || expected.IsMultiStep != reviewed.IsMultiStep
            || !string.Equals(expected.ScopeSummary, reviewed.ScopeSummary, StringComparison.Ordinal)
            || !string.Equals(expected.Summary, reviewed.Summary, StringComparison.Ordinal)
            || expected.Steps is null
            || reviewed.Steps is null
            || expected.Steps.Count != reviewed.Steps.Count)
        {
            return false;
        }

        for (var index = 0; index < expected.Steps.Count; index++)
        {
            if (!Equals(expected.Steps[index], reviewed.Steps[index]))
            {
                return false;
            }
        }

        return true;
    }

    private sealed record StoredConfirmation(
        string PlanHash,
        string PrincipalId,
        DateTimeOffset IssuedUtc,
        DateTimeOffset ExpiresUtc,
        bool Consumed);
}