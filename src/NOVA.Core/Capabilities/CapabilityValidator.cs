using System.Text.RegularExpressions;
using NOVA.Contracts.Capabilities;

namespace NOVA.Core.Capabilities;

internal sealed record CapabilityValidationProblem(string Code, string Message);

/// <summary>
/// Validates declarative capability metadata before it can enter the registry.
/// Messages never echo untrusted raw field values.
/// </summary>
internal static class CapabilityValidator
{
    private const int MaxDisplayNameLength = 100;
    private const int MaxDescriptionLength = 500;
    private const int MaxCategoryLength = 50;
    private const int MaxVerificationLength = 500;
    private const int MaxFieldDescriptionLength = 200;
    private const int MaxImplementationReferenceLength = 200;
    private const int MaxStringParameterLength = 10_000;

    private static readonly Regex IdPattern = new(
        "^[a-z][a-z0-9_-]*(\\.[a-z0-9][a-z0-9_-]*)+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex PermissionPattern = new(
        "^[a-z][a-z0-9_-]*(\\.[a-z0-9][a-z0-9_-]*)+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex VersionPattern = new(
        "^\\d{1,4}\\.\\d{1,4}\\.\\d{1,4}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ParameterNamePattern = new(
        "^[a-z][A-Za-z0-9_]{0,49}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ImplementationReferencePattern = new(
        "^[A-Za-z][A-Za-z0-9_-]*(\\.[A-Za-z0-9_][A-Za-z0-9_-]*)*$",
        RegexOptions.CultureInvariant);

    private static readonly Regex CategoryPattern = new(
        "^[A-Za-z][A-Za-z0-9 ._-]{0,49}$",
        RegexOptions.CultureInvariant);

    public static bool IsValidId(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 100
        && IdPattern.IsMatch(value);

    public static bool IsValidPermission(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 100
        && PermissionPattern.IsMatch(value);

    public static bool IsValidVersion(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 20
        && VersionPattern.IsMatch(value);

    public static List<CapabilityValidationProblem> Validate(CapabilityDescriptor descriptor, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var problems = new List<CapabilityValidationProblem>();

        if (!IsValidId(descriptor.Id))
        {
            problems.Add(new("capability.invalid_id", "Capability identifier must be lowercase dot-separated segments."));
        }

        if (!IsValidVersion(descriptor.Version))
        {
            problems.Add(new("capability.invalid_version", "Capability version must use major.minor.patch numeric segments."));
        }

        ValidateRequiredText(descriptor.DisplayName, "displayName", MaxDisplayNameLength, problems);
        ValidateRequiredText(descriptor.Description, "description", MaxDescriptionLength, problems);
        ValidateRequiredText(descriptor.VerificationStrategy, "verificationStrategy", MaxVerificationLength, problems);

        if (string.IsNullOrWhiteSpace(descriptor.Category)
            || descriptor.Category.Length > MaxCategoryLength
            || !CategoryPattern.IsMatch(descriptor.Category.Trim()))
        {
            problems.Add(new("capability.invalid_category", "Capability category is missing or invalid."));
        }

        if (!Enum.IsDefined(descriptor.Risk))
        {
            problems.Add(new("capability.invalid_risk", "Capability risk tier is not supported."));
        }

        if (!Enum.IsDefined(descriptor.ImplementationKind))
        {
            problems.Add(new("capability.invalid_implementation", "Capability implementation kind is not supported."));
        }

        ValidateImplementationReference(descriptor.ImplementationReference, problems);
        ValidateCompatibility(descriptor.Compatibility, problems);
        ValidatePermissions(descriptor.RequiredPermissions, problems);
        ValidateInputs(descriptor.Inputs, problems);
        ValidateOutputs(descriptor.Outputs, problems);
        ValidateDependencies(descriptor, problems);

        if (descriptor.TimeoutSeconds is < 1 or > CapabilityContract.MaxTimeoutSeconds)
        {
            problems.Add(new(
                "capability.invalid_timeout",
                $"Capability timeout must be between 1 and {CapabilityContract.MaxTimeoutSeconds} seconds."));
        }

        if (Enum.IsDefined(descriptor.Risk)
            && descriptor.Risk != CapabilityRiskLevel.ReadOnly
            && !descriptor.RequiresConfirmation)
        {
            problems.Add(new(
                "capability.confirmation_required",
                "Non-read-only capabilities must declare that confirmation is required."));
        }

        if (descriptor.Risk == CapabilityRiskLevel.Restricted && enabled)
        {
            problems.Add(new(
                "capability.restricted_must_be_disabled",
                "Restricted capabilities must be disabled."));
        }

        return problems;
    }

    private static void ValidateRequiredText(
        string? value,
        string field,
        int maxLength,
        List<CapabilityValidationProblem> problems)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            problems.Add(new("capability.missing_field", $"Capability field '{field}' is required."));
            return;
        }

        if (value.Length > maxLength)
        {
            problems.Add(new("capability.field_too_long", $"Capability field '{field}' exceeds its maximum length."));
        }

        if (value.Any(char.IsControl))
        {
            problems.Add(new("capability.invalid_characters", $"Capability field '{field}' contains control characters."));
        }
    }

    private static void ValidateImplementationReference(
        string? reference,
        List<CapabilityValidationProblem> problems)
    {
        if (string.IsNullOrEmpty(reference)
            || reference.Length > MaxImplementationReferenceLength
            || reference.Contains("..", StringComparison.Ordinal)
            || !ImplementationReferencePattern.IsMatch(reference))
        {
            problems.Add(new(
                "capability.invalid_implementation_reference",
                "Implementation reference must be a safe logical identifier, not a path or command."));
        }
    }

    private static void ValidateCompatibility(
        CapabilityCompatibilityRequirement? compatibility,
        List<CapabilityValidationProblem> problems)
    {
        if (compatibility is null)
        {
            return;
        }

        if (!Enum.IsDefined(compatibility.Platform) || compatibility.Platform == CapabilityPlatform.Unknown)
        {
            problems.Add(new("capability.invalid_compatibility", "Capability platform requirement is not supported."));
        }

        if (!Enum.IsDefined(compatibility.Architecture) || compatibility.Architecture == CapabilityArchitecture.Unknown)
        {
            problems.Add(new("capability.invalid_compatibility", "Capability architecture requirement is not supported."));
        }

        if (compatibility.MinimumPlatformVersion is not null
            && (compatibility.MinimumPlatformVersion.Major < 0
                || compatibility.MinimumPlatformVersion.Minor < 0
                || compatibility.MinimumPlatformVersion.Build < -1
                || compatibility.MinimumPlatformVersion.Revision < -1))
        {
            problems.Add(new("capability.invalid_compatibility", "Minimum platform version must not be negative."));
        }
    }

    private static void ValidatePermissions(
        IReadOnlyList<string>? permissions,
        List<CapabilityValidationProblem> problems)
    {
        if (permissions is null
            || permissions.Count == 0
            || permissions.Count > CapabilityContract.MaxPermissionsPerCapability)
        {
            problems.Add(new(
                "capability.invalid_permissions",
                $"Capability must declare between 1 and {CapabilityContract.MaxPermissionsPerCapability} permissions."));
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var permission in permissions)
        {
            if (!IsValidPermission(permission) || !seen.Add(permission))
            {
                problems.Add(new(
                    "capability.invalid_permissions",
                    "Capability permissions must be unique lowercase dot-separated identifiers."));
                return;
            }
        }
    }

    private static void ValidateInputs(
        IReadOnlyList<CapabilityParameterDescriptor>? inputs,
        List<CapabilityValidationProblem> problems)
    {
        if (inputs is null)
        {
            problems.Add(new("capability.invalid_input", "Capability inputs must be declared."));
            return;
        }

        if (inputs.Count > CapabilityContract.MaxInputsPerCapability)
        {
            problems.Add(new("capability.too_many_inputs", "Capability declares too many input parameters."));
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            if (input is null
                || string.IsNullOrEmpty(input.Name)
                || input.Name.Length > 50
                || !ParameterNamePattern.IsMatch(input.Name)
                || !seen.Add(input.Name))
            {
                problems.Add(new(
                    "capability.invalid_input",
                    "Input parameter names must be unique and use lower camel case."));
                continue;
            }

            if (input.Description is null
                || input.Description.Length > MaxFieldDescriptionLength
                || input.Description.Any(char.IsControl))
            {
                problems.Add(new("capability.invalid_input", "Input parameter description is invalid."));
            }

            if (!Enum.IsDefined(input.Type))
            {
                problems.Add(new("capability.invalid_input", "Input parameter type is not supported."));
                continue;
            }

            switch (input.Type)
            {
                case CapabilityParameterType.String:
                    if (input.Minimum is not null
                        || input.Maximum is not null
                        || input.MaximumLength is null
                        || input.MaximumLength is < 1 or > MaxStringParameterLength
                        || input.MinimumLength is < 0
                        || (input.MinimumLength is int minLength && minLength > input.MaximumLength))
                    {
                        problems.Add(new(
                            "capability.invalid_input",
                            "String input parameters require bounded minimum and maximum lengths."));
                    }

                    break;
                case CapabilityParameterType.Integer:
                    if (input.MinimumLength is not null
                        || input.MaximumLength is not null
                        || input.Minimum is null
                        || input.Maximum is null
                        || input.Minimum > input.Maximum)
                    {
                        problems.Add(new(
                            "capability.invalid_input",
                            "Integer input parameters require a bounded minimum and maximum."));
                    }

                    break;
                case CapabilityParameterType.Boolean:
                    if (input.MinimumLength is not null
                        || input.MaximumLength is not null
                        || input.Minimum is not null
                        || input.Maximum is not null)
                    {
                        problems.Add(new(
                            "capability.invalid_input",
                            "Boolean input parameters must not declare numeric or length bounds."));
                    }

                    break;
            }
        }
    }

    private static void ValidateOutputs(
        IReadOnlyList<CapabilityOutputFieldDescriptor>? outputs,
        List<CapabilityValidationProblem> problems)
    {
        if (outputs is null)
        {
            problems.Add(new("capability.invalid_output", "Capability outputs must be declared."));
            return;
        }

        if (outputs.Count > CapabilityContract.MaxOutputsPerCapability)
        {
            problems.Add(new("capability.too_many_outputs", "Capability declares too many output fields."));
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var output in outputs)
        {
            if (output is null
                || string.IsNullOrEmpty(output.Name)
                || output.Name.Length > 50
                || !ParameterNamePattern.IsMatch(output.Name)
                || !seen.Add(output.Name))
            {
                problems.Add(new(
                    "capability.invalid_output",
                    "Output field names must be unique and use lower camel case."));
                continue;
            }

            if (!Enum.IsDefined(output.Type))
            {
                problems.Add(new("capability.invalid_output", "Output field type is not supported."));
            }

            if (output.Description is null
                || output.Description.Length > MaxFieldDescriptionLength
                || output.Description.Any(char.IsControl))
            {
                problems.Add(new("capability.invalid_output", "Output field description is invalid."));
            }
        }
    }

    private static void ValidateDependencies(
        CapabilityDescriptor descriptor,
        List<CapabilityValidationProblem> problems)
    {
        if (descriptor.Dependencies is null)
        {
            problems.Add(new("capability.invalid_dependency", "Capability dependencies must be declared."));
            return;
        }

        if (descriptor.Dependencies.Count > CapabilityContract.MaxDependenciesPerCapability)
        {
            problems.Add(new("capability.too_many_dependencies", "Capability declares too many dependencies."));
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dependency in descriptor.Dependencies)
        {
            if (!IsValidId(dependency)
                || string.Equals(dependency, descriptor.Id, StringComparison.Ordinal)
                || !seen.Add(dependency))
            {
                problems.Add(new(
                    "capability.invalid_dependency",
                    "Dependencies must be unique registered identifiers and cannot reference the capability itself."));
                return;
            }
        }
    }
}
