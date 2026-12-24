using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

internal sealed record ValidatedPowerShellRequest(
    RegisteredPowerShellModule Module,
    ApprovedPowerShellFunction Function,
    string CorrelationId,
    int TimeoutMilliseconds,
    IReadOnlyDictionary<string, PowerShellParameterValue> Parameters);

internal sealed record PowerShellRequestValidationResult(
    ValidatedPowerShellRequest? Request,
    string CorrelationId,
    string ModuleId,
    string ModuleVersion,
    string FunctionId,
    string? ErrorCode,
    string? SafeMessage)
{
    public bool IsValid => Request is not null;
}

internal static class PowerShellRequestValidator
{
    private const string ValidCorrelationCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._:-";

    public static PowerShellRequestValidationResult Validate(
        PowerShellInvocationRequest? request,
        IReadOnlyDictionary<string, RegisteredPowerShellModule> modules,
        int defaultTimeoutMilliseconds)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        if (request is null)
        {
            return Failure(correlationId, string.Empty, string.Empty, string.Empty, "request_invalid", "A request is required.");
        }

        var moduleId = SafeText(request.ModuleId, PowerShellHostContract.MaxIdentifierLength);
        var functionId = SafeText(request.FunctionId, PowerShellHostContract.MaxFunctionNameLength);
        var moduleVersion = string.Empty;

        if (request.CorrelationId is not null)
        {
            if (!IsValidCorrelationId(request.CorrelationId))
            {
                return Failure(correlationId, moduleId, moduleVersion, functionId, "correlation_id_invalid", "A valid correlation identifier is required.");
            }

            correlationId = request.CorrelationId;
        }

        if (string.IsNullOrEmpty(moduleId) ||
            request.ModuleId is null ||
            !modules.TryGetValue(request.ModuleId, out var module))
        {
            return Failure(correlationId, moduleId, moduleVersion, functionId, "module_not_allowed", "The requested PowerShell module is not approved.");
        }

        moduleVersion = module.Descriptor.ModuleVersion;
        var function = module.FindFunction(functionId);
        if (function is null)
        {
            return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "function_not_allowed", "The requested PowerShell function is not approved.");
        }

        if (request.Parameters is null)
        {
            return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "parameters_required", "Typed parameters are required.");
        }

        if (request.Parameters.Count > PowerShellHostContract.MaxParameters)
        {
            return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "parameters_limited", "Too many parameters were supplied.");
        }

        var declaredParameters = function.Parameters.ToDictionary(parameter => parameter.Name, StringComparer.Ordinal);
        var normalizedParameters = new Dictionary<string, PowerShellParameterValue>(StringComparer.Ordinal);
        foreach (var (name, value) in request.Parameters)
        {
            if (string.IsNullOrEmpty(name) || !declaredParameters.TryGetValue(name, out var declaration))
            {
                return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "parameter_not_allowed", "An unsupported parameter was supplied.");
            }

            if (value is null)
            {
                return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "parameter_invalid_type", "A parameter value is missing.");
            }

            var parameterError = ValidateParameterValue(declaration, value);
            if (parameterError is not null)
            {
                return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, parameterError, "The typed parameters did not pass validation.");
            }

            normalizedParameters.Add(name, value);
        }

        foreach (var declaration in function.Parameters)
        {
            if (declaration.Required && !normalizedParameters.ContainsKey(declaration.Name))
            {
                return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "parameter_missing", "A required parameter is missing.");
            }
        }

        var timeoutMilliseconds = request.TimeoutMilliseconds ?? defaultTimeoutMilliseconds;
        if (timeoutMilliseconds < PowerShellHostContract.MinTimeoutMilliseconds ||
            timeoutMilliseconds > PowerShellHostContract.MaxTimeoutMilliseconds)
        {
            return Failure(correlationId, module.Descriptor.ModuleId, moduleVersion, functionId, "timeout_invalid", "The requested timeout is outside allowed bounds.");
        }

        return new PowerShellRequestValidationResult(
            new ValidatedPowerShellRequest(
                module,
                function,
                correlationId,
                timeoutMilliseconds,
                normalizedParameters),
            correlationId,
            module.Descriptor.ModuleId,
            moduleVersion,
            function.FunctionId,
            null,
            null);
    }

    private static string? ValidateParameterValue(
        ApprovedPowerShellParameter declaration,
        PowerShellParameterValue value)
    {
        if (value.Kind != declaration.Kind)
        {
            return "parameter_invalid_type";
        }

        switch (declaration.Kind)
        {
            case PowerShellValueKind.String:
            {
                var text = value.StringValue;
                if (text is null || text.Length < declaration.MinimumStringLength || text.Length > declaration.MaximumStringLength)
                {
                    return "parameter_invalid_length";
                }

                if (text.Contains('\0', StringComparison.Ordinal))
                {
                    return "parameter_invalid_value";
                }

                return null;
            }
            case PowerShellValueKind.Integer:
                if (value.IntegerValue < declaration.MinimumIntegerValue || value.IntegerValue > declaration.MaximumIntegerValue)
                {
                    return "parameter_invalid_range";
                }

                return null;
            case PowerShellValueKind.Boolean:
                return null;
            default:
                return "parameter_invalid_schema";
        }
    }

    private static bool IsValidCorrelationId(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= PowerShellHostContract.MaxCorrelationIdLength &&
        value.All(character => ValidCorrelationCharacters.Contains(character, StringComparison.Ordinal));

    private static string SafeText(string? value, int maximumLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length > maximumLength)
        {
            return string.Empty;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return string.Empty;
            }
        }

        return value;
    }

    private static PowerShellRequestValidationResult Failure(
        string correlationId,
        string moduleId,
        string moduleVersion,
        string functionId,
        string errorCode,
        string safeMessage) =>
        new(null, correlationId, moduleId, moduleVersion, functionId, errorCode, safeMessage);
}
