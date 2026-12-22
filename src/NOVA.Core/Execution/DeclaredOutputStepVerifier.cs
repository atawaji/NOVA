using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Core.Execution;

/// <summary>
/// Default step result verifier. It checks that returned outputs only use declared
/// output fields, that each value matches its declared type and is internally
/// consistent, and that a capability declaring outputs returns at least one value.
/// </summary>
public sealed class DeclaredOutputStepVerifier : IPlanStepVerifier
{
    /// <inheritdoc />
    public StepVerificationResult Verify(
        ValidatedPlanStep step,
        IReadOnlyDictionary<string, PlanParameterValue> outputs)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(outputs);

        var declared = new Dictionary<string, CapabilityOutputFieldDescriptor>(StringComparer.Ordinal);
        foreach (var field in step.Descriptor.Outputs ?? Array.Empty<CapabilityOutputFieldDescriptor>())
        {
            if (field is not null)
            {
                declared[field.Name] = field;
            }
        }

        foreach (var pair in outputs)
        {
            if (!declared.TryGetValue(pair.Key, out var field))
            {
                return StepVerificationResult.Failure(
                    "verification_output_not_declared",
                    "The step returned an undeclared output field.");
            }

            var value = pair.Value;
            if (value is null || !MatchesDeclaredType(field.Type, value) || !IsConsistent(value))
            {
                return StepVerificationResult.Failure(
                    "verification_output_type_invalid",
                    "A returned output field does not match its declared type.");
            }

            if (value.Kind == PlanParameterKind.String
                && (value.StringValue is null
                    || value.StringValue.Length > PlanContract.MaxStringParameterLength))
            {
                return StepVerificationResult.Failure(
                    "verification_output_type_invalid",
                    "A returned text output field exceeds the safe length limit.");
            }
        }

        if (declared.Count > 0 && outputs.Count == 0)
        {
            return StepVerificationResult.Failure(
                "verification_output_missing",
                "The step returned no declared output fields.");
        }

        return StepVerificationResult.Success(
            $"Verified {outputs.Count} declared output field(s). Strategy: {step.Descriptor.VerificationStrategy}");
    }

    private static bool MatchesDeclaredType(
        CapabilityParameterType declaredType,
        PlanParameterValue value) =>
        (declaredType, value.Kind) switch
        {
            (CapabilityParameterType.String, PlanParameterKind.String) => true,
            (CapabilityParameterType.Boolean, PlanParameterKind.Boolean) => true,
            (CapabilityParameterType.Integer, PlanParameterKind.Integer) => true,
            _ => false
        };

    private static bool IsConsistent(PlanParameterValue value) => value.Kind switch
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
}
