using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NOVA.Spike.PowerShell;

internal sealed class HostRequest
{
    public int SchemaVersion { get; init; } = 1;
    public required string CorrelationId { get; init; }
    public required string ModuleId { get; init; }
    public required string FunctionId { get; init; }
    public required Dictionary<string, object?> Parameters { get; init; }
    public int TimeoutMs { get; init; }
}

internal sealed record HostResult
{
    public int SchemaVersion { get; init; }
    public string CorrelationId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public JsonElement? Data { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public string? ErrorCode { get; init; }
    public string? SafeMessage { get; init; }
    public string StartedUtc { get; init; } = string.Empty;
    public double DurationMs { get; init; }
    public string ModuleId { get; init; } = string.Empty;
    public string ModuleVersion { get; init; } = string.Empty;
    public string FunctionId { get; init; } = string.Empty;

    public static HostResult Failed(string correlationId, string functionId, string errorCode, string safeMessage) =>
        new()
        {
            SchemaVersion = 1,
            CorrelationId = correlationId,
            Status = "Failed",
            ErrorCode = errorCode,
            SafeMessage = safeMessage,
            StartedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ModuleId = "nova.spike.echo",
            ModuleVersion = "1.0.0",
            FunctionId = functionId,
        };

    public static HostResult Cancelled(string correlationId, string functionId, string errorCode, string safeMessage) =>
        new()
        {
            SchemaVersion = 1,
            CorrelationId = correlationId,
            Status = "Cancelled",
            ErrorCode = errorCode,
            SafeMessage = safeMessage,
            StartedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ModuleId = "nova.spike.echo",
            ModuleVersion = "1.0.0",
            FunctionId = functionId,
        };
}

internal sealed class InputValidationException : Exception
{
    public InputValidationException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

internal static class InputValidator
{
    public static IReadOnlyDictionary<string, object?> Validate(string functionId, IReadOnlyDictionary<string, JsonElement> parameters)
    {
        switch (functionId)
        {
            case "Get-NovaSpikeEcho":
            {
                EnsureOnlyKeys(parameters, "text", "repeat");
                if (!parameters.TryGetValue("text", out var textElement) || textElement.ValueKind != JsonValueKind.String)
                {
                    throw new InputValidationException("parameter_invalid_text", "text must be a string.");
                }
                var text = textElement.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(text) || text.Length > 128)
                {
                    throw new InputValidationException("parameter_invalid_text", "text must be 1-128 non-whitespace characters.");
                }
                var repeat = 1;
                if (parameters.TryGetValue("repeat", out var repeatElement))
                {
                    if (repeatElement.ValueKind != JsonValueKind.Number || !repeatElement.TryGetInt32(out repeat) || repeat < 1 || repeat > 5)
                    {
                        throw new InputValidationException("parameter_invalid_repeat", "repeat must be an integer from 1 to 5.");
                    }
                }
                return new Dictionary<string, object?> { ["text"] = text, ["repeat"] = repeat };
            }
            case "Test-NovaSpikeSlow":
            {
                EnsureOnlyKeys(parameters, "delayMilliseconds");
                var delay = 5000;
                if (parameters.TryGetValue("delayMilliseconds", out var delayElement))
                {
                    if (delayElement.ValueKind != JsonValueKind.Number || !delayElement.TryGetInt32(out delay) || delay < 1 || delay > 30000)
                    {
                        throw new InputValidationException("parameter_invalid_delay", "delayMilliseconds must be an integer from 1 to 30000.");
                    }
                }
                return new Dictionary<string, object?> { ["delayMilliseconds"] = delay };
            }
            case "Test-NovaSpikeFailure":
            {
                EnsureOnlyKeys(parameters, "message");
                var message = "Expected spike failure.";
                if (parameters.TryGetValue("message", out var messageElement))
                {
                    if (messageElement.ValueKind != JsonValueKind.String)
                    {
                        throw new InputValidationException("parameter_invalid_message", "message must be a string.");
                    }
                    message = messageElement.GetString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(message) || message.Length > 200)
                    {
                        throw new InputValidationException("parameter_invalid_message", "message must be 1-200 characters.");
                    }
                }
                return new Dictionary<string, object?> { ["message"] = message };
            }
            default:
                throw new InputValidationException("function_not_allowed", "Only allowlisted functions may be invoked.");
        }
    }

    private static void EnsureOnlyKeys(IReadOnlyDictionary<string, JsonElement> parameters, params string[] allowed)
    {
        foreach (var key in parameters.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw new InputValidationException("parameter_not_allowed", $"Unsupported parameter '{key}'.");
            }
        }
    }
}

internal static class ProtocolValidator
{
    private static readonly HashSet<string> AllowedStatuses = new(StringComparer.Ordinal) { "Succeeded", "Failed", "Rejected", "Cancelled" };

    public static HostResult ParseResponse(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || System.Text.Encoding.UTF8.GetByteCount(line) > 65536)
        {
            throw new InvalidOperationException("Protocol response is empty or exceeds the line-size limit.");
        }
        return JsonSerializer.Deserialize<HostResult>(line, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? throw new InvalidOperationException("Protocol response could not be parsed.");
    }

    public static void ValidateResponse(HostResult result, string expectedFunctionId, string expectedCorrelationId)
    {
        if (result.SchemaVersion != 1)
        {
            throw new InvalidOperationException("Unexpected protocol schema version.");
        }
        if (!AllowedStatuses.Contains(result.Status))
        {
            throw new InvalidOperationException($"Unexpected protocol status '{result.Status}'.");
        }
        if (!string.Equals(result.CorrelationId, expectedCorrelationId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Protocol correlation identifier mismatch.");
        }
        if (!string.Equals(result.ModuleId, "nova.spike.echo", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Protocol module identifier mismatch.");
        }
        if (!string.Equals(result.ModuleVersion, "1.0.0", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Protocol module version mismatch.");
        }
        if (!string.Equals(result.FunctionId, expectedFunctionId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Protocol function identifier mismatch.");
        }
        if (string.IsNullOrWhiteSpace(result.StartedUtc) || !DateTimeOffset.TryParse(result.StartedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            throw new InvalidOperationException("Protocol timestamp is missing or malformed.");
        }
        if (double.IsNaN(result.DurationMs) || double.IsInfinity(result.DurationMs) || result.DurationMs < 0)
        {
            throw new InvalidOperationException("Protocol duration is invalid.");
        }
        if (result.Warnings is null)
        {
            throw new InvalidOperationException("Protocol warnings array is missing.");
        }
        if (result.Status == "Succeeded")
        {
            if (result.Data is null || !string.IsNullOrEmpty(result.ErrorCode) || !string.IsNullOrEmpty(result.SafeMessage))
            {
                throw new InvalidOperationException("Succeeded response must carry data and no error fields.");
            }
        }
        else if (string.IsNullOrWhiteSpace(result.ErrorCode) || string.IsNullOrWhiteSpace(result.SafeMessage))
        {
            throw new InvalidOperationException("Non-success response must carry an error code and safe message.");
        }
    }

    public static void ValidateEcho(HostResult result)
    {
        if (!IsEcho(result, "NOVA host", 2, 18))
        {
            throw new InvalidOperationException("Echo data failed typed structured-output validation.");
        }
    }

    public static bool IsEcho(HostResult result, string expectedText, int expectedRepeat, int expectedLength)
    {
        if (result.Status != "Succeeded" || result.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return false;
        }
        return data.TryGetProperty("schemaVersion", out var schema) && schema.ValueKind == JsonValueKind.Number && schema.GetInt32() == 1
            && data.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String && string.Equals(text.GetString(), expectedText, StringComparison.Ordinal)
            && data.TryGetProperty("repeat", out var repeat) && repeat.ValueKind == JsonValueKind.Number && repeat.GetInt32() == expectedRepeat
            && data.TryGetProperty("length", out var length) && length.ValueKind == JsonValueKind.Number && length.GetInt32() == expectedLength;
    }
}
