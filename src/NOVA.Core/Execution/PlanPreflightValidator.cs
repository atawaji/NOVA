using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Core.Execution;

/// <summary>
/// Validates declarative plan drafts against the capability registry before any
/// authorization or execution is allowed. Validation resolves capabilities, checks
/// typed parameters and dependencies, produces a stable dependency order and binds
/// the exact descriptors into a canonical SHA-256 plan hash. Diagnostics never echo
/// raw parameter values or untrusted identifiers.
/// </summary>
public sealed class PlanPreflightValidator
{
    private static readonly Regex StepIdPattern = new(
        "^[A-Za-z][A-Za-z0-9._-]{0,63}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex SafeParameterNamePattern = new(
        "^[a-z][A-Za-z0-9]{0,49}$",
        RegexOptions.CultureInvariant);

    private readonly ICapabilityRegistry _registry;

    /// <summary>Creates a preflight validator over the capability registry.</summary>
    /// <param name="registry">Capability registry used to resolve metadata.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is null.</exception>
    public PlanPreflightValidator(ICapabilityRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>Validates a declarative plan draft and produces a canonical validated plan.</summary>
    /// <param name="draft">Untrusted declarative plan draft.</param>
    /// <returns>The validation outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is null.</exception>
    public PlanValidationResult Validate(PlanDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var issues = new List<PlanValidationIssue>();
        void AddIssue(string code, string message, int? stepIndex = null, string? parameterName = null)
        {
            if (issues.Count < PlanContract.MaxValidationIssues)
            {
                issues.Add(new PlanValidationIssue(code, message, stepIndex, parameterName));
            }
        }

        if (!string.Equals(
            draft.SchemaVersion,
            PlanContract.CurrentSchemaVersion,
            StringComparison.Ordinal))
        {
            AddIssue("plan_schema_unsupported", "The plan schema version is not supported.");
        }

        var steps = draft.Steps ?? Array.Empty<PlanStepDraft>();
        if (steps.Count == 0)
        {
            AddIssue("plan_steps_missing", "A plan must contain at least one step.");
        }
        else if (steps.Count > PlanContract.MaxPlanSteps)
        {
            AddIssue(
                "plan_too_many_steps",
                $"A plan may contain at most {PlanContract.MaxPlanSteps} steps.");
        }

        if (issues.Count > 0)
        {
            return PlanValidationResult.Invalid(issues.ToArray());
        }

        var candidates = new CandidateStep?[steps.Count];
        var candidateList = new List<CandidateStep>(steps.Count);
        var byStepId = new Dictionary<string, int>(StringComparer.Ordinal);
        var duplicateStepIds = false;

        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            if (step is null)
            {
                AddIssue("step_missing", "The plan contains a missing step.", index);
                continue;
            }

            var stepIdValid = !string.IsNullOrWhiteSpace(step.StepId)
                && step.StepId.Length <= PlanContract.MaxStepIdLength
                && StepIdPattern.IsMatch(step.StepId);
            if (!stepIdValid)
            {
                AddIssue("step_id_invalid", "The step identifier is missing or invalid.", index);
                continue;
            }

            if (!byStepId.TryAdd(step.StepId, index))
            {
                duplicateStepIds = true;
                AddIssue("step_id_duplicate", "The step identifier is used more than once.", index);
                continue;
            }

            if (string.IsNullOrWhiteSpace(step.CapabilityId))
            {
                AddIssue("capability_required", "The step does not name a capability.", index);
                continue;
            }

            var requestedVersion = string.IsNullOrWhiteSpace(step.Version) ? null : step.Version;
            var resolution = _registry.Resolve(step.CapabilityId, requestedVersion);
            if (!resolution.IsResolved || resolution.Descriptor is null)
            {
                AddIssue(
                    resolution.ReasonCode,
                    resolution.Message,
                    index);
                continue;
            }

            var descriptor = resolution.Descriptor;
            if (descriptor.Risk == CapabilityRiskLevel.Restricted)
            {
                AddIssue(
                    "capability_restricted",
                    "The capability is in a restricted risk tier and cannot be planned.",
                    index);
                continue;
            }

            var normalized = ValidateParameters(index, descriptor, step.Parameters, AddIssue);
            if (normalized is null)
            {
                continue;
            }

            var candidate = new CandidateStep(index, step.StepId, descriptor, normalized, step.DependsOn);
            candidates[index] = candidate;
            candidateList.Add(candidate);
        }

        if (issues.Count > 0 || duplicateStepIds || candidateList.Count != steps.Count)
        {
            if (issues.Count == 0)
            {
                AddIssue("plan_invalid", "The plan contains an invalid step.");
            }

            return PlanValidationResult.Invalid(issues.ToArray());
        }

        var dependencies = new IReadOnlyList<int>[steps.Count];
        var normalizedDependsOn = new IReadOnlyList<string>[steps.Count];
        for (var index = 0; index < candidateList.Count; index++)
        {
            var candidate = candidateList[index];
            var declared = candidate.RawDependsOn ?? Array.Empty<string>();
            var prerequisiteIndices = new List<int>();
            var normalizedIds = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var dependencyId in declared)
            {
                if (string.IsNullOrWhiteSpace(dependencyId)
                    || !byStepId.TryGetValue(dependencyId, out var prerequisiteIndex))
                {
                    AddIssue(
                        "step_dependency_unknown",
                        "The step depends on a step that is not declared in the plan.",
                        candidate.DeclaredIndex);
                    continue;
                }

                if (!seen.Add(dependencyId))
                {
                    AddIssue(
                        "step_dependency_duplicate",
                        "The step declares the same dependency more than once.",
                        candidate.DeclaredIndex);
                    continue;
                }

                prerequisiteIndices.Add(prerequisiteIndex);
                normalizedIds.Add(dependencyId);
            }

            dependencies[candidate.DeclaredIndex] = prerequisiteIndices;
            normalizedIds.Sort(StringComparer.Ordinal);
            normalizedDependsOn[candidate.DeclaredIndex] = normalizedIds;
        }

        if (issues.Count > 0)
        {
            return PlanValidationResult.Invalid(issues.ToArray());
        }

        if (!PlanDependencyResolver.TryResolve(dependencies, out var order))
        {
            AddIssue("plan_dependency_cycle", "The plan contains a dependency cycle.");
            return PlanValidationResult.Invalid(issues.ToArray());
        }

        var validatedSteps = new List<ValidatedPlanStep>(order.Count);
        for (var position = 0; position < order.Count; position++)
        {
            var declaredIndex = order[position];
            var candidate = candidates[declaredIndex]
                ?? throw new InvalidOperationException("Validated plan candidate was missing.");
            var definitionHash = PlanCanonicalizer.ComputeDefinitionHash(candidate.Descriptor);
            validatedSteps.Add(new ValidatedPlanStep(
                candidate.StepId,
                position + 1,
                candidate.Descriptor,
                definitionHash,
                candidate.Parameters,
                new ReadOnlyCollection<string>(normalizedDependsOn[declaredIndex].ToArray())));
        }

        var readOnlySteps = new ReadOnlyCollection<ValidatedPlanStep>(validatedSteps);
        var requiredPermissions = readOnlySteps
            .SelectMany(step => step.Descriptor.RequiredPermissions ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();
        var requiresConfirmation = readOnlySteps.Any(step => step.Descriptor.RequiresConfirmation);
        var highestRisk = readOnlySteps
            .Select(step => step.Descriptor.Risk)
            .DefaultIfEmpty(CapabilityRiskLevel.ReadOnly)
            .Max();

        var plan = new ValidatedPlan(
            PlanContract.CurrentSchemaVersion,
            string.Empty,
            readOnlySteps,
            new ReadOnlyCollection<string>(requiredPermissions),
            requiresConfirmation,
            highestRisk);
        var planHash = PlanCanonicalizer.ComputePlanHash(plan.SchemaVersion, plan.Steps);
        plan = plan with { PlanHash = planHash };
        return PlanValidationResult.Valid(plan);
    }

    /// <summary>
    /// Re-runs preflight against the current registry snapshot and verifies that an
    /// existing validated plan still has unchanged capability definitions and hash.
    /// </summary>
    internal PlanValidationResult ValidateExisting(ValidatedPlan? plan)
    {
        if (plan is null)
        {
            return PlanValidationResult.Invalid(new PlanValidationIssue(
                "plan_missing",
                "A validated plan is required."));
        }

        if (!string.Equals(
            plan.SchemaVersion,
            PlanContract.CurrentSchemaVersion,
            StringComparison.Ordinal))
        {
            return PlanValidationResult.Invalid(new PlanValidationIssue(
                "plan_schema_unsupported",
                "The plan schema version is not supported."));
        }

        if (plan.Steps is null || plan.Steps.Count == 0)
        {
            return PlanValidationResult.Invalid(new PlanValidationIssue(
                "plan_steps_missing",
                "A plan must contain at least one step."));
        }

        var draftSteps = new List<PlanStepDraft>(plan.Steps.Count);
        var originalById = new Dictionary<string, ValidatedPlanStep>(StringComparer.Ordinal);
        foreach (var step in plan.Steps)
        {
            if (step is null || step.Descriptor is null || string.IsNullOrWhiteSpace(step.StepId))
            {
                return PlanValidationResult.Invalid(new PlanValidationIssue(
                    "step_missing",
                    "The plan contains a missing or incomplete step."));
            }

            if (!originalById.TryAdd(step.StepId, step))
            {
                return PlanValidationResult.Invalid(new PlanValidationIssue(
                    "step_id_duplicate",
                    "The step identifier is used more than once."));
            }

            draftSteps.Add(new PlanStepDraft(
                step.StepId,
                step.Descriptor.Id,
                step.Descriptor.Version,
                step.Parameters,
                step.DependsOn));
        }

        var result = Validate(new PlanDraft
        {
            SchemaVersion = plan.SchemaVersion,
            Steps = draftSteps
        });
        if (!result.IsValid || result.Plan is null)
        {
            return result;
        }

        foreach (var freshStep in result.Plan.Steps)
        {
            if (originalById.TryGetValue(freshStep.StepId, out var originalStep)
                && !string.Equals(
                    originalStep.DefinitionHash,
                    freshStep.DefinitionHash,
                    StringComparison.Ordinal))
            {
                return PlanValidationResult.Invalid(new PlanValidationIssue(
                    "capability_definition_changed",
                    "A capability definition changed after preflight validation.",
                    freshStep.ExecutionOrder - 1));
            }
        }

        if (!string.Equals(plan.PlanHash, result.Plan.PlanHash, StringComparison.Ordinal))
        {
            return PlanValidationResult.Invalid(new PlanValidationIssue(
                "plan_hash_mismatch",
                "The validated plan no longer matches its canonical plan hash."));
        }

        return result;
    }

    private static IReadOnlyDictionary<string, PlanParameterValue>? ValidateParameters(
        int stepIndex,
        CapabilityDescriptor descriptor,
        IReadOnlyDictionary<string, PlanParameterValue>? supplied,
        Action<string, string, int?, string?> addIssue)
    {
        var parameters = supplied ?? new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        var declared = new Dictionary<string, CapabilityParameterDescriptor>(StringComparer.Ordinal);
        foreach (var input in descriptor.Inputs ?? Array.Empty<CapabilityParameterDescriptor>())
        {
            if (input is not null)
            {
                declared[input.Name] = input;
            }
        }

        var issueStart = 0;
        void AddParameterIssue(string code, string message, string? name)
        {
            issueStart++;
            addIssue(code, message, stepIndex, name);
        }

        foreach (var key in parameters.Keys)
        {
            if (!declared.ContainsKey(key ?? string.Empty))
            {
                var safeName = key is not null && SafeParameterNamePattern.IsMatch(key) ? key : null;
                AddParameterIssue(
                    "parameter_not_allowed",
                    "An undeclared parameter was supplied.",
                    safeName);
            }
        }

        var normalized = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        foreach (var input in declared.Values)
        {
            if (!parameters.TryGetValue(input.Name, out var value) || value is null)
            {
                if (input.Required)
                {
                    AddParameterIssue(
                        "parameter_required",
                        "A required parameter is missing.",
                        input.Name);
                }

                continue;
            }

            if (!MatchesDeclaredKind(input.Type, value.Kind))
            {
                AddParameterIssue(
                    "parameter_type_invalid",
                    "A parameter value has the wrong type.",
                    input.Name);
                continue;
            }

            if (!IsConsistentValue(value))
            {
                AddParameterIssue(
                    "parameter_value_invalid",
                    "A parameter value is malformed.",
                    input.Name);
                continue;
            }

            switch (input.Type)
            {
                case CapabilityParameterType.String:
                {
                    var text = value.StringValue ?? string.Empty;
                    var minimum = input.MinimumLength ?? 0;
                    var maximum = input.MaximumLength ?? PlanContract.MaxStringParameterLength;
                    if (text.Length < minimum
                        || text.Length > maximum
                        || text.Length > PlanContract.MaxStringParameterLength)
                    {
                        AddParameterIssue(
                            "parameter_out_of_range",
                            "A string parameter is outside its allowed length.",
                            input.Name);
                        continue;
                    }

                    normalized[input.Name] = PlanParameterValue.FromString(text);
                    break;
                }
                case CapabilityParameterType.Boolean:
                    normalized[input.Name] = PlanParameterValue.FromBoolean(value.BooleanValue ?? false);
                    break;
                case CapabilityParameterType.Integer:
                {
                    var number = value.IntegerValue ?? 0;
                    var minimum = input.Minimum ?? int.MinValue;
                    var maximum = input.Maximum ?? int.MaxValue;
                    if (number < minimum || number > maximum)
                    {
                        AddParameterIssue(
                            "parameter_out_of_range",
                            "An integer parameter is outside its allowed range.",
                            input.Name);
                        continue;
                    }

                    normalized[input.Name] = PlanParameterValue.FromInteger(number);
                    break;
                }
                default:
                    AddParameterIssue(
                        "parameter_type_unsupported",
                        "A declared parameter type is not supported.",
                        input.Name);
                    break;
            }
        }

        return issueStart == 0
            ? new ReadOnlyDictionary<string, PlanParameterValue>(normalized)
            : null;
    }

    private static bool MatchesDeclaredKind(
        CapabilityParameterType declaredType,
        PlanParameterKind valueKind) =>
        (declaredType, valueKind) switch
        {
            (CapabilityParameterType.String, PlanParameterKind.String) => true,
            (CapabilityParameterType.Boolean, PlanParameterKind.Boolean) => true,
            (CapabilityParameterType.Integer, PlanParameterKind.Integer) => true,
            _ => false
        };

    private static bool IsConsistentValue(PlanParameterValue value) => value.Kind switch
    {
        PlanParameterKind.String =>
            value.StringValue is not null
            && value.BooleanValue is null
            && value.IntegerValue is null,
        PlanParameterKind.Boolean =>
            value.BooleanValue is not null
            && value.StringValue is null
            && value.IntegerValue is null,
        PlanParameterKind.Integer =>
            value.IntegerValue is not null
            && value.StringValue is null
            && value.BooleanValue is null,
        _ => false
    };

    private sealed record CandidateStep(
        int DeclaredIndex,
        string StepId,
        CapabilityDescriptor Descriptor,
        IReadOnlyDictionary<string, PlanParameterValue> Parameters,
        IReadOnlyList<string>? RawDependsOn);
}
