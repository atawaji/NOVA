using System.Globalization;

namespace NOVA.Spike.CapabilityBoundary;

public sealed class CapabilityBoundary
{
    private const int MaxPlanSteps = 16;
    private readonly CapabilityRegistry _registry;
    private readonly AuditLog _audit = new();
    private readonly Dictionary<string, ConfirmationRecord> _confirmations = new(StringComparer.Ordinal);
    private readonly object _confirmationGate = new();

    public CapabilityBoundary(CapabilityRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public AuditLog Audit => _audit;

    public PlanValidationResult Validate(ProposedPlan proposal, string correlationId, string principalId)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var errors = new List<string>();
        var validatedSteps = new List<ValidatedStep>();
        string? firstCapability = null;

        if (proposal.Steps is null || proposal.Steps.Count == 0)
        {
            errors.Add("empty_plan");
        }
        else if (proposal.Steps.Count > MaxPlanSteps)
        {
            errors.Add("plan_too_large");
        }
        else
        {
            for (var index = 0; index < proposal.Steps.Count; index++)
            {
                var proposedStep = proposal.Steps[index];
                if (proposedStep is null)
                {
                    errors.Add("step_missing");
                    continue;
                }
                firstCapability ??= proposedStep.CapabilityId;
                if (string.IsNullOrWhiteSpace(proposedStep.CapabilityId))
                {
                    errors.Add($"step[{index}]:capability_required");
                    continue;
                }
                var lookup = _registry.Lookup(proposedStep.CapabilityId);
                if (!lookup.Found)
                {
                    errors.Add($"step[{index}]:unknown_capability");
                    continue;
                }
                if (!lookup.Enabled || lookup.Handler is null)
                {
                    errors.Add($"step[{index}]:capability_disabled");
                    continue;
                }
                var normalized = ValidateParameters(index, lookup.Handler.Descriptor, proposedStep.Parameters, errors);
                if (normalized is not null)
                {
                    validatedSteps.Add(new ValidatedStep(index, lookup.Handler.Descriptor, normalized));
                }
            }
        }

        if (errors.Count > 0)
        {
            _audit.Record(correlationId, principalId, "plan.validation", "rejected", firstCapability, reasonCode: errors[0]);
            return PlanValidationResult.Invalid(errors.ToArray());
        }

        var plan = new ValidatedPlan(PlanHasher.Compute(validatedSteps), validatedSteps);
        _audit.Record(correlationId, principalId, "plan.validation", "accepted", planHash: plan.PlanHash);
        return PlanValidationResult.Valid(plan);
    }

    public AuthorizationDecision Authorize(ValidatedPlan plan, AuthorizationContext context, string correlationId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.PrincipalId))
        {
            var missingForAnonymous = plan.RequiredPermissions.OrderBy(p => p, StringComparer.Ordinal).ToArray();
            _audit.Record(correlationId, "anonymous", "plan.authorization", "denied", planHash: plan.PlanHash, reasonCode: "principal_required");
            return AuthorizationDecision.Deny(missingForAnonymous);
        }

        var missing = plan.RequiredPermissions
            .Where(permission => !context.GrantedPermissions.Contains(permission))
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();
        if (missing.Length > 0)
        {
            _audit.Record(correlationId, context.PrincipalId, "plan.authorization", "denied", planHash: plan.PlanHash, reasonCode: "permission_missing");
            return AuthorizationDecision.Deny(missing);
        }

        _audit.Record(correlationId, context.PrincipalId, "plan.authorization", "granted", planHash: plan.PlanHash);
        return AuthorizationDecision.Grant();
    }

    public ConfirmationRecord IssueConfirmation(
        ValidatedPlan plan,
        string principalId,
        DateTimeOffset issuedUtc,
        TimeSpan lifetime,
        string correlationId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.RequiresConfirmation)
        {
            throw new InvalidOperationException("The plan does not require explicit confirmation.");
        }
        if (string.IsNullOrWhiteSpace(principalId))
        {
            throw new ArgumentException("A principal is required to issue a confirmation.", nameof(principalId));
        }
        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Confirmation lifetime must be positive.");
        }

        var record = new ConfirmationRecord(
            Guid.NewGuid().ToString("N"),
            plan.PlanHash,
            principalId,
            issuedUtc,
            issuedUtc.Add(lifetime),
            Consumed: false,
            ConsumedUtc: null);
        lock (_confirmationGate)
        {
            _confirmations.Add(record.ConfirmationId, record);
        }
        _audit.Record(correlationId, principalId, "confirmation.issued", "accepted", planHash: plan.PlanHash, reasonCode: record.ConfirmationId);
        return record;
    }

    public async Task<ExecutionResult> ExecuteAsync(
        ValidatedPlan plan,
        AuthorizationContext context,
        string? confirmationId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);

        var authorization = Authorize(plan, context, correlationId);
        if (!authorization.Allowed)
        {
            _audit.Record(correlationId, context.PrincipalId, "execution", "denied", planHash: plan.PlanHash, reasonCode: authorization.ReasonCode);
            return ExecutionResult.Denied("authorization_denied", "The principal is not authorized to execute the validated plan.");
        }

        if (plan.RequiresConfirmation)
        {
            var confirmationError = ValidateAndConsumeConfirmation(plan, context.PrincipalId, confirmationId, correlationId);
            if (confirmationError is not null)
            {
                _audit.Record(correlationId, context.PrincipalId, "execution", "denied", planHash: plan.PlanHash, reasonCode: confirmationError);
                return ExecutionResult.Denied(confirmationError, "Execution requires a valid, unused confirmation bound to this exact validated plan.");
            }
        }

        var outputs = new List<StepOutput>();
        foreach (var step in plan.Steps.OrderBy(s => s.Index))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _audit.Record(correlationId, context.PrincipalId, "execution", "cancelled", step.Descriptor.Id, plan.PlanHash, "cancellation_requested");
                return ExecutionResult.Cancelled("Execution was cancelled before the step could run.");
            }

            var lookup = _registry.Lookup(step.Descriptor.Id);
            if (!lookup.Found || !lookup.Enabled || lookup.Handler is null)
            {
                _audit.Record(correlationId, context.PrincipalId, "capability.execution", "rejected", step.Descriptor.Id, plan.PlanHash, "capability_unavailable");
                return ExecutionResult.Rejected("capability_unavailable", "A validated capability is no longer available.");
            }

            if (!SameDefinition(step.Descriptor, lookup.Handler.Descriptor))
            {
                _audit.Record(correlationId, context.PrincipalId, "capability.execution", "rejected", step.Descriptor.Id, plan.PlanHash, "capability_definition_changed");
                return ExecutionResult.Rejected("capability_definition_changed", "A validated capability definition changed after validation.");
            }

            _audit.Record(correlationId, context.PrincipalId, "capability.execution", "started", step.Descriptor.Id, plan.PlanHash);
            try
            {
                var data = await lookup.Handler.ExecuteAsync(step.Parameters, cancellationToken).ConfigureAwait(false);
                outputs.Add(new StepOutput(step.Descriptor.Id, data));
                _audit.Record(correlationId, context.PrincipalId, "capability.execution", "succeeded", step.Descriptor.Id, plan.PlanHash);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _audit.Record(correlationId, context.PrincipalId, "capability.execution", "cancelled", step.Descriptor.Id, plan.PlanHash, "cancellation_requested");
                _audit.Record(correlationId, context.PrincipalId, "execution", "cancelled", step.Descriptor.Id, plan.PlanHash, "cancellation_requested");
                return ExecutionResult.Cancelled("Execution was cancelled; the interrupted step did not commit.");
            }
            catch (Exception)
            {
                _audit.Record(correlationId, context.PrincipalId, "capability.execution", "failed", step.Descriptor.Id, plan.PlanHash, "capability_error");
                _audit.Record(correlationId, context.PrincipalId, "execution", "failed", step.Descriptor.Id, plan.PlanHash, "capability_error");
                return ExecutionResult.Failed("The capability failed. Diagnostics were redacted.");
            }
        }

        _audit.Record(correlationId, context.PrincipalId, "execution", "succeeded", planHash: plan.PlanHash);
        return ExecutionResult.Succeeded(outputs);
    }

    private string? ValidateAndConsumeConfirmation(
        ValidatedPlan plan,
        string principalId,
        string? confirmationId,
        string correlationId)
    {
        if (string.IsNullOrWhiteSpace(confirmationId))
        {
            _audit.Record(correlationId, principalId, "confirmation.validation", "denied", planHash: plan.PlanHash, reasonCode: "confirmation_required");
            return "confirmation_required";
        }

        lock (_confirmationGate)
        {
            if (!_confirmations.TryGetValue(confirmationId, out var record))
            {
                _audit.Record(correlationId, principalId, "confirmation.validation", "denied", planHash: plan.PlanHash, reasonCode: "confirmation_unknown");
                return "confirmation_unknown";
            }
            if (!string.Equals(record.PrincipalId, principalId, StringComparison.Ordinal))
            {
                _audit.Record(correlationId, principalId, "confirmation.validation", "denied", planHash: plan.PlanHash, reasonCode: "confirmation_principal_mismatch");
                return "confirmation_principal_mismatch";
            }
            if (!string.Equals(record.PlanHash, plan.PlanHash, StringComparison.Ordinal))
            {
                _audit.Record(correlationId, principalId, "confirmation.validation", "denied", planHash: plan.PlanHash, reasonCode: "confirmation_plan_mismatch");
                return "confirmation_plan_mismatch";
            }
            if (record.Consumed)
            {
                _audit.Record(correlationId, principalId, "confirmation.validation", "denied", planHash: plan.PlanHash, reasonCode: "confirmation_already_used");
                return "confirmation_already_used";
            }
            if (record.ExpiresUtc <= DateTimeOffset.UtcNow)
            {
                _audit.Record(correlationId, principalId, "confirmation.validation", "denied", planHash: plan.PlanHash, reasonCode: "confirmation_expired");
                return "confirmation_expired";
            }

            _confirmations[confirmationId] = record with { Consumed = true, ConsumedUtc = DateTimeOffset.UtcNow };
            _audit.Record(correlationId, principalId, "confirmation.validation", "accepted", planHash: plan.PlanHash);
            return null;
        }
    }

    private static bool SameDefinition(CapabilityDescriptor expected, CapabilityDescriptor actual) =>
        string.Equals(expected.Id, actual.Id, StringComparison.Ordinal)
        && string.Equals(expected.Version, actual.Version, StringComparison.Ordinal)
        && expected.Risk == actual.Risk
        && expected.RequiresConfirmation == actual.RequiresConfirmation
        && expected.IsIdempotent == actual.IsIdempotent
        && expected.RequiredPermissions.OrderBy(p => p, StringComparer.Ordinal)
            .SequenceEqual(actual.RequiredPermissions.OrderBy(p => p, StringComparer.Ordinal), StringComparer.Ordinal)
        && expected.Parameters.OrderBy(p => p.Name, StringComparer.Ordinal)
            .SequenceEqual(actual.Parameters.OrderBy(p => p.Name, StringComparer.Ordinal));

    private static IReadOnlyDictionary<string, object?>? ValidateParameters(
        int stepIndex,
        CapabilityDescriptor descriptor,
        IReadOnlyDictionary<string, object?>? supplied,
        List<string> errors)
    {
        var parameters = supplied ?? new Dictionary<string, object?>();
        var declared = descriptor.Parameters.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var before = errors.Count;

        foreach (var key in parameters.Keys)
        {
            if (!declared.ContainsKey(key))
            {
                errors.Add($"step[{stepIndex}]:parameter_not_allowed:{key}");
            }
        }

        var normalized = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var parameter in descriptor.Parameters)
        {
            var hasValue = parameters.TryGetValue(parameter.Name, out var raw) && raw is not null;
            if (!hasValue)
            {
                if (parameter.Required)
                {
                    errors.Add($"step[{stepIndex}]:parameter_missing:{parameter.Name}");
                }
                continue;
            }

            switch (parameter.Type)
            {
                case CapabilityParameterType.String:
                {
                    if (raw is not string text)
                    {
                        errors.Add($"step[{stepIndex}]:parameter_type_invalid:{parameter.Name}");
                        break;
                    }
                    if ((parameter.MinLength is int min && text.Length < min) || (parameter.MaxLength is int max && text.Length > max))
                    {
                        errors.Add($"step[{stepIndex}]:parameter_out_of_range:{parameter.Name}");
                        break;
                    }
                    normalized[parameter.Name] = text;
                    break;
                }
                case CapabilityParameterType.Boolean:
                {
                    if (raw is not bool flag)
                    {
                        errors.Add($"step[{stepIndex}]:parameter_type_invalid:{parameter.Name}");
                        break;
                    }
                    normalized[parameter.Name] = flag;
                    break;
                }
                case CapabilityParameterType.Integer:
                {
                    if (raw is not int number)
                    {
                        errors.Add($"step[{stepIndex}]:parameter_type_invalid:{parameter.Name}");
                        break;
                    }
                    if ((parameter.Min is int min && number < min) || (parameter.Max is int max && number > max))
                    {
                        errors.Add($"step[{stepIndex}]:parameter_out_of_range:{parameter.Name}");
                        break;
                    }
                    normalized[parameter.Name] = number;
                    break;
                }
                default:
                    errors.Add($"step[{stepIndex}]:parameter_type_unsupported:{parameter.Name}");
                    break;
            }
        }

        return errors.Count == before ? normalized : null;
    }
}
