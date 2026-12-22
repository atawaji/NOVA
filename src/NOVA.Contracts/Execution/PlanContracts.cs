using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Conversation;
using NOVA.Contracts.Language;

namespace NOVA.Contracts.Execution;

/// <summary>
/// Version constants and safety limits for declarative plans and preflight validation.
/// </summary>
public static class PlanContract
{
    /// <summary>Schema version accepted for declarative plan drafts.</summary>
    public const string CurrentSchemaVersion = "1";

    /// <summary>Maximum number of steps allowed in one plan.</summary>
    public const int MaxPlanSteps = 16;

    /// <summary>Maximum character length of a step identifier.</summary>
    public const int MaxStepIdLength = 64;

    /// <summary>Maximum character length of a string parameter or output value.</summary>
    public const int MaxStringParameterLength = 10_000;

    /// <summary>Maximum number of validation issues retained for one plan.</summary>
    public const int MaxValidationIssues = 100;

    /// <summary>Default timeout used when a capability descriptor omits a valid timeout.</summary>
    public const int DefaultTimeoutSeconds = 30;

    /// <summary>Maximum timeout accepted for one capability step, in seconds.</summary>
    public const int MaxTimeoutSeconds = CapabilityContract.MaxTimeoutSeconds;
}

/// <summary>Typed value kind carried by declarative plan parameters and structured outputs.</summary>
public enum PlanParameterKind
{
    /// <summary>Text value.</summary>
    String,

    /// <summary>Boolean value.</summary>
    Boolean,

    /// <summary>32-bit integer value.</summary>
    Integer
}

/// <summary>
/// One typed plan parameter or structured output value. Use the factory methods to
/// create consistent values; preflight rejects malformed combinations.
/// </summary>
public sealed record PlanParameterValue
{
    /// <summary>Value kind.</summary>
    public required PlanParameterKind Kind { get; init; }

    /// <summary>Text value when <see cref="Kind"/> is <see cref="PlanParameterKind.String"/>.</summary>
    public string? StringValue { get; init; }

    /// <summary>Boolean value when <see cref="Kind"/> is <see cref="PlanParameterKind.Boolean"/>.</summary>
    public bool? BooleanValue { get; init; }

    /// <summary>Integer value when <see cref="Kind"/> is <see cref="PlanParameterKind.Integer"/>.</summary>
    public int? IntegerValue { get; init; }

    /// <summary>Creates a string parameter value.</summary>
    /// <param name="value">Non-null text value.</param>
    /// <returns>A typed string value.</returns>
    public static PlanParameterValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new PlanParameterValue
        {
            Kind = PlanParameterKind.String,
            StringValue = value
        };
    }

    /// <summary>Creates a boolean parameter value.</summary>
    /// <param name="value">Boolean value.</param>
    /// <returns>A typed boolean value.</returns>
    public static PlanParameterValue FromBoolean(bool value) =>
        new()
        {
            Kind = PlanParameterKind.Boolean,
            BooleanValue = value
        };

    /// <summary>Creates an integer parameter value.</summary>
    /// <param name="value">32-bit integer value.</param>
    /// <returns>A typed integer value.</returns>
    public static PlanParameterValue FromInteger(int value) =>
        new()
        {
            Kind = PlanParameterKind.Integer,
            IntegerValue = value
        };
}

/// <summary>
/// One declarative step in a plan draft. It names a capability and carries typed
/// parameters and optional step dependencies; it contains no command or script.
/// </summary>
/// <param name="StepId">Stable identifier unique within the plan.</param>
/// <param name="CapabilityId">Proposed registered capability identifier.</param>
/// <param name="Version">Optional exact capability version to require.</param>
/// <param name="Parameters">Typed named parameter values, if any.</param>
/// <param name="DependsOn">Step identifiers that must execute before this step.</param>
public sealed record PlanStepDraft(
    string StepId,
    string CapabilityId,
    string? Version = null,
    IReadOnlyDictionary<string, PlanParameterValue>? Parameters = null,
    IReadOnlyList<string>? DependsOn = null);

/// <summary>
/// Declarative, unverified plan draft. It is untrusted data until preflight
/// validation against the capability registry succeeds.
/// </summary>
public sealed record PlanDraft
{
    /// <summary>Schema version stamped on the draft.</summary>
    public string SchemaVersion { get; init; } = PlanContract.CurrentSchemaVersion;

    /// <summary>Declared steps in proposal order; dependencies are resolved during preflight.</summary>
    public IReadOnlyList<PlanStepDraft> Steps { get; init; } = Array.Empty<PlanStepDraft>();

    /// <summary>
    /// Maps a language-layer <see cref="PlanProposal"/> into an unverified plan draft.
    /// String parameters are preserved without coercion, null slots are omitted so
    /// preflight reports missing required parameters, and capability-level dependency
    /// claims are mapped only to earlier steps with the same capability. The result
    /// is still untrusted and must pass preflight validation and authorization.
    /// </summary>
    /// <param name="proposal">Declarative language proposal.</param>
    /// <returns>An unverified plan draft.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="proposal"/> is null.</exception>
    public static PlanDraft FromLanguageProposal(PlanProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var proposedSteps = proposal.Steps ?? Array.Empty<PlanProposalStep>();
        var stepIds = Enumerable.Range(0, proposedSteps.Count)
            .Select(index => $"step-{index + 1}")
            .ToArray();

        var steps = new List<PlanStepDraft>(proposedSteps.Count);
        for (var index = 0; index < proposedSteps.Count; index++)
        {
            var step = proposedSteps[index];
            if (step is null)
            {
                steps.Add(new PlanStepDraft(stepIds[index], string.Empty));
                continue;
            }

            var parameters = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
            if (step.Parameters is not null)
            {
                foreach (var pair in step.Parameters)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value is not null)
                    {
                        parameters[pair.Key] = PlanParameterValue.FromString(pair.Value);
                    }
                }
            }

            var dependencies = new List<string>();
            if (step.Dependencies is not null)
            {
                foreach (var dependency in step.Dependencies)
                {
                    if (string.IsNullOrWhiteSpace(dependency))
                    {
                        continue;
                    }

                    var matched = false;
                    for (var earlier = 0; earlier < index; earlier++)
                    {
                        if (string.Equals(
                            proposedSteps[earlier]?.CapabilityId,
                            dependency,
                            StringComparison.Ordinal))
                        {
                            dependencies.Add(stepIds[earlier]);
                            matched = true;
                        }
                    }

                    if (!matched)
                    {
                        // Preserve the claim so preflight reports an unknown dependency
                        // instead of silently dropping it.
                        dependencies.Add(dependency);
                    }
                }
            }

            steps.Add(new PlanStepDraft(
                stepIds[index],
                step.CapabilityId ?? string.Empty,
                Version: null,
                parameters,
                dependencies.Distinct(StringComparer.Ordinal).ToArray()));
        }

        return new PlanDraft
        {
            SchemaVersion = PlanContract.CurrentSchemaVersion,
            Steps = steps
        };
    }

    /// <summary>
    /// Maps a display-only conversation action card into an unverified plan draft.
    /// The mapping is identical to <see cref="FromLanguageProposal"/>: string
    /// parameters are preserved without coercion, null slots are omitted so preflight
    /// reports missing required parameters, and capability-level dependency claims are
    /// mapped only to earlier steps with the same capability. The result is still
    /// untrusted and must pass preflight validation and authorization.
    /// </summary>
    /// <param name="actionCard">Declarative conversation action card.</param>
    /// <returns>An unverified plan draft.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="actionCard"/> is null.</exception>
    public static PlanDraft FromConversationActionCard(ConversationActionCard actionCard)
    {
        ArgumentNullException.ThrowIfNull(actionCard);
        var proposedSteps = actionCard.Steps ?? Array.Empty<ConversationActionStep>();
        var stepIds = Enumerable.Range(0, proposedSteps.Count)
            .Select(index => $"step-{index + 1}")
            .ToArray();

        var steps = new List<PlanStepDraft>(proposedSteps.Count);
        for (var index = 0; index < proposedSteps.Count; index++)
        {
            var step = proposedSteps[index];
            if (step is null)
            {
                steps.Add(new PlanStepDraft(stepIds[index], string.Empty));
                continue;
            }

            var parameters = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
            if (step.Parameters is not null)
            {
                foreach (var pair in step.Parameters)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value is not null)
                    {
                        parameters[pair.Key] = PlanParameterValue.FromString(pair.Value);
                    }
                }
            }

            var dependencies = new List<string>();
            if (step.Dependencies is not null)
            {
                foreach (var dependency in step.Dependencies)
                {
                    if (string.IsNullOrWhiteSpace(dependency))
                    {
                        continue;
                    }

                    var matched = false;
                    for (var earlier = 0; earlier < index; earlier++)
                    {
                        if (string.Equals(
                            proposedSteps[earlier]?.CapabilityId,
                            dependency,
                            StringComparison.Ordinal))
                        {
                            dependencies.Add(stepIds[earlier]);
                            matched = true;
                        }
                    }

                    if (!matched)
                    {
                        // Preserve the claim so preflight reports an unknown dependency
                        // instead of silently dropping it.
                        dependencies.Add(dependency);
                    }
                }
            }

            steps.Add(new PlanStepDraft(
                stepIds[index],
                step.CapabilityId ?? string.Empty,
                Version: null,
                parameters,
                dependencies.Distinct(StringComparer.Ordinal).ToArray()));
        }

        return new PlanDraft
        {
            SchemaVersion = PlanContract.CurrentSchemaVersion,
            Steps = steps
        };
    }
}

/// <summary>
/// One privacy-safe preflight validation problem. Messages never echo raw parameter
/// values, raw capability identifiers or raw step identifiers.
/// </summary>
/// <param name="Code">Stable machine-readable issue code.</param>
/// <param name="Message">Safe explanation for display or diagnostics.</param>
/// <param name="StepIndex">Zero-based declared step index when the issue belongs to a step.</param>
/// <param name="ParameterName">Declared or safely shaped parameter name when applicable.</param>
public sealed record PlanValidationIssue(
    string Code,
    string Message,
    int? StepIndex = null,
    string? ParameterName = null);

/// <summary>Outcome of preflight validation for a declarative plan draft.</summary>
/// <param name="IsValid">True only when the draft produced a canonical validated plan.</param>
/// <param name="Plan">Canonical validated plan when <paramref name="IsValid"/> is true.</param>
/// <param name="Issues">Validation issues; empty when valid.</param>
/// <param name="Message">Safe summary text.</param>
public sealed record PlanValidationResult(
    bool IsValid,
    ValidatedPlan? Plan,
    IReadOnlyList<PlanValidationIssue> Issues,
    string Message)
{
    /// <summary>Creates a successful preflight result.</summary>
    /// <param name="plan">Validated plan.</param>
    /// <returns>A valid result.</returns>
    public static PlanValidationResult Valid(ValidatedPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new PlanValidationResult(
            true,
            plan,
            Array.Empty<PlanValidationIssue>(),
            "The plan passed preflight validation.");
    }

    /// <summary>Creates a rejected preflight result with a safe summary message.</summary>
    /// <param name="issues">Validation issues.</param>
    /// <returns>An invalid result.</returns>
    public static PlanValidationResult Invalid(params PlanValidationIssue[] issues)
    {
        var safeIssues = issues ?? Array.Empty<PlanValidationIssue>();
        var message = safeIssues.Length == 0
            ? "The plan failed preflight validation."
            : $"The plan failed preflight validation with {safeIssues.Length} issue(s).";
        return new PlanValidationResult(false, null, safeIssues, message);
    }
}

/// <summary>
/// One validated and canonically ordered plan step. The descriptor and definition hash
/// snapshot what preflight checked so execution can detect capability definition changes.
/// </summary>
/// <param name="StepId">Stable step identifier.</param>
/// <param name="ExecutionOrder">One-based execution order position.</param>
/// <param name="Descriptor">Capability metadata snapshot from the registry.</param>
/// <param name="DefinitionHash">Canonical SHA-256 hash of the descriptor snapshot.</param>
/// <param name="Parameters">Validated typed parameters.</param>
/// <param name="DependsOn">Step identifiers that must execute before this step.</param>
public sealed record ValidatedPlanStep(
    string StepId,
    int ExecutionOrder,
    CapabilityDescriptor Descriptor,
    string DefinitionHash,
    IReadOnlyDictionary<string, PlanParameterValue> Parameters,
    IReadOnlyList<string> DependsOn);

/// <summary>
/// Canonical validated plan produced only by preflight validation. It carries the
/// exact capability definitions, validated parameters, resolved order, aggregated
/// permissions and risk, and the SHA-256 plan hash bound to authorization.
/// </summary>
/// <param name="SchemaVersion">Plan schema version.</param>
/// <param name="PlanHash">Canonical SHA-256 plan hash.</param>
/// <param name="Steps">Steps in resolved execution order.</param>
/// <param name="RequiredPermissions">Sorted unique permissions required by all steps.</param>
/// <param name="RequiresConfirmation">True when any step requires explicit confirmation.</param>
/// <param name="HighestRisk">Highest risk tier across all steps.</param>
public sealed record ValidatedPlan(
    string SchemaVersion,
    string PlanHash,
    IReadOnlyList<ValidatedPlanStep> Steps,
    IReadOnlyList<string> RequiredPermissions,
    bool RequiresConfirmation,
    CapabilityRiskLevel HighestRisk)
{
    /// <summary>Number of steps in the plan.</summary>
    public int StepCount => Steps.Count;
}
