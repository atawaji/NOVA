using System.Security.Cryptography;
using System.Text.Json;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Core.Execution;

/// <summary>
/// Deterministic canonical hashing for capability definitions and validated plans.
/// Encoding uses fixed field order, ordinal sorting and explicit value type tags so
/// parameter order, delimiters and lookalike values cannot collide.
/// </summary>
internal static class PlanCanonicalizer
{
    public static string ComputeDefinitionHash(CapabilityDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("id", descriptor.Id);
            writer.WriteString("version", descriptor.Version);
            writer.WriteString("displayName", descriptor.DisplayName);
            writer.WriteString("description", descriptor.Description);
            writer.WriteString("category", descriptor.Category);

            writer.WriteStartArray("inputs");
            foreach (var input in (descriptor.Inputs ?? Array.Empty<CapabilityParameterDescriptor>())
                .Where(item => item is not null)
                .OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("name", input.Name);
                writer.WriteString("type", input.Type.ToString());
                writer.WriteBoolean("required", input.Required);
                writer.WriteString("description", input.Description);
                WriteNullableNumber(writer, "minimumLength", input.MinimumLength);
                WriteNullableNumber(writer, "maximumLength", input.MaximumLength);
                WriteNullableNumber(writer, "minimum", input.Minimum);
                WriteNullableNumber(writer, "maximum", input.Maximum);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("outputs");
            foreach (var output in (descriptor.Outputs ?? Array.Empty<CapabilityOutputFieldDescriptor>())
                .Where(item => item is not null)
                .OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("name", output.Name);
                writer.WriteString("type", output.Type.ToString());
                writer.WriteString("description", output.Description);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("permissions");
            foreach (var permission in (descriptor.RequiredPermissions ?? Array.Empty<string>())
                .OrderBy(item => item, StringComparer.Ordinal))
            {
                writer.WriteStringValue(permission);
            }

            writer.WriteEndArray();

            writer.WriteString("risk", descriptor.Risk.ToString());
            writer.WriteBoolean("requiresConfirmation", descriptor.RequiresConfirmation);
            writer.WriteBoolean("isIdempotent", descriptor.IsIdempotent);
            writer.WriteBoolean("supportsCancellation", descriptor.SupportsCancellation);
            writer.WriteNumber("timeoutSeconds", descriptor.TimeoutSeconds);
            writer.WriteString("implementationKind", descriptor.ImplementationKind.ToString());
            writer.WriteString("implementationReference", descriptor.ImplementationReference);

            writer.WriteStartArray("dependencies");
            foreach (var dependency in (descriptor.Dependencies ?? Array.Empty<string>())
                .OrderBy(item => item, StringComparer.Ordinal))
            {
                writer.WriteStringValue(dependency);
            }

            writer.WriteEndArray();

            var compatibility = descriptor.Compatibility ?? CapabilityCompatibilityRequirement.Any;
            writer.WriteStartObject("compatibility");
            writer.WriteString("platform", compatibility.Platform.ToString());
            writer.WriteString("minimumPlatformVersion", compatibility.MinimumPlatformVersion?.ToString());
            writer.WriteString("architecture", compatibility.Architecture.ToString());
            writer.WriteEndObject();

            writer.WriteString("verificationStrategy", descriptor.VerificationStrategy);
            writer.WriteEndObject();
        }

        return ComputeHex(buffer);
    }

    public static string ComputePlanHash(string schemaVersion, IReadOnlyList<ValidatedPlanStep> steps)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaVersion);
        ArgumentNullException.ThrowIfNull(steps);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("schemaVersion", schemaVersion);
            writer.WriteStartArray("steps");
            foreach (var step in steps.OrderBy(item => item.ExecutionOrder))
            {
                var descriptor = step.Descriptor;
                writer.WriteStartObject();
                writer.WriteNumber("executionOrder", step.ExecutionOrder);
                writer.WriteString("stepId", step.StepId);
                writer.WriteString("capabilityId", descriptor.Id);
                writer.WriteString("capabilityVersion", descriptor.Version);
                writer.WriteString("definitionHash", step.DefinitionHash);
                writer.WriteString("risk", descriptor.Risk.ToString());
                writer.WriteBoolean("requiresConfirmation", descriptor.RequiresConfirmation);
                writer.WriteBoolean("isIdempotent", descriptor.IsIdempotent);

                writer.WriteStartArray("permissions");
                foreach (var permission in (descriptor.RequiredPermissions ?? Array.Empty<string>())
                    .OrderBy(item => item, StringComparer.Ordinal))
                {
                    writer.WriteStringValue(permission);
                }

                writer.WriteEndArray();

                writer.WriteStartArray("dependsOn");
                foreach (var dependency in (step.DependsOn ?? Array.Empty<string>())
                    .OrderBy(item => item, StringComparer.Ordinal))
                {
                    writer.WriteStringValue(dependency);
                }

                writer.WriteEndArray();

                writer.WriteStartArray("parameters");
                foreach (var parameter in step.Parameters.OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", parameter.Key);
                    WriteTypedValue(writer, parameter.Value);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return ComputeHex(buffer);
    }

    private static void WriteNullableNumber(Utf8JsonWriter writer, string name, int? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteNumber(name, value.Value);
        }
    }

    private static void WriteTypedValue(Utf8JsonWriter writer, PlanParameterValue value)
    {
        switch (value.Kind)
        {
            case PlanParameterKind.String:
                writer.WriteString("kind", "string");
                writer.WriteString("value", value.StringValue);
                break;
            case PlanParameterKind.Boolean:
                writer.WriteString("kind", "boolean");
                writer.WriteBoolean("value", value.BooleanValue ?? false);
                break;
            case PlanParameterKind.Integer:
                writer.WriteString("kind", "integer");
                writer.WriteNumber("value", value.IntegerValue ?? 0);
                break;
            default:
                throw new InvalidOperationException("Validated plan parameters must have a supported type.");
        }
    }

    private static string ComputeHex(MemoryStream buffer) =>
        Convert.ToHexString(SHA256.HashData(buffer.ToArray())).ToLowerInvariant();
}
