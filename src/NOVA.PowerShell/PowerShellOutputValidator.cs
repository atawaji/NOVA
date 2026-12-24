using System.Text.Json;
using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

internal static class PowerShellOutputValidator
{
    public static bool Validate(
        JsonElement? data,
        ApprovedPowerShellFunction function,
        out string errorCode)
    {
        if (data is not { ValueKind: JsonValueKind.Object } element)
        {
            errorCode = "output_invalid";
            return false;
        }

        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.TryAdd(property.Name, property.Value))
            {
                errorCode = "output_invalid";
                return false;
            }
        }

        var declared = function.Outputs.ToDictionary(output => output.Name, StringComparer.Ordinal);
        if (properties.Keys.Any(name => !declared.ContainsKey(name)))
        {
            errorCode = "output_invalid";
            return false;
        }

        foreach (var output in function.Outputs)
        {
            if (!properties.TryGetValue(output.Name, out var value))
            {
                if (output.Required)
                {
                    errorCode = "output_invalid";
                    return false;
                }

                continue;
            }

            var valid = output.Kind switch
            {
                PowerShellValueKind.String =>
                    value.ValueKind == JsonValueKind.String &&
                    value.GetString() is { } text &&
                    text.Length <= output.MaximumStringLength,
                PowerShellValueKind.Integer =>
                    value.ValueKind == JsonValueKind.Number &&
                    value.TryGetInt64(out _),
                PowerShellValueKind.Boolean =>
                    value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False,
                _ => false
            };

            if (!valid)
            {
                errorCode = "output_invalid";
                return false;
            }
        }

        errorCode = string.Empty;
        return true;
    }
}

