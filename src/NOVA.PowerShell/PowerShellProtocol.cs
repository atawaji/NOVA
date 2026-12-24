using System.Globalization;
using System.Text;
using System.Text.Json;
using NOVA.Contracts.Automation;

namespace NOVA.PowerShell;

internal sealed class PowerShellProtocolException : Exception
{
    public PowerShellProtocolException(string errorCode, string safeMessage)
        : base(safeMessage)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

internal sealed record WorkerReadyInfo(
    string ModuleId,
    string ModuleVersion,
    string ScriptSha256,
    string ManifestSha256,
    string PsVersion,
    string PsEdition);

internal sealed record WorkerResponseInfo(
    string CorrelationId,
    string Status,
    JsonElement? Data,
    IReadOnlyList<string> Warnings,
    string? ErrorCode,
    string SafeMessage,
    DateTimeOffset StartedUtc,
    double DurationMs,
    string ModuleId,
    string ModuleVersion,
    string FunctionId);

internal static class PowerShellProtocol
{
    private const int MaxErrorCodeLength = 64;
    private const int MaxSafeMessageLength = 300;
    private const int MaxWarningLength = PowerShellHostContract.MaxWarningLength;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonDocumentOptions StrictDocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 8
    };

    private static readonly string[] ReadyFields =
    [
        "protocolVersion",
        "status",
        "moduleId",
        "moduleVersion",
        "moduleScriptSha256",
        "moduleManifestSha256",
        "psVersion",
        "psEdition"
    ];

    private static readonly string[] InitFailureFields =
    [
        "protocolVersion",
        "status",
        "errorCode",
        "safeMessage"
    ];

    private static readonly string[] ResponseFields =
    [
        "schemaVersion",
        "correlationId",
        "status",
        "data",
        "warnings",
        "errorCode",
        "safeMessage",
        "startedUtc",
        "durationMs",
        "moduleId",
        "moduleVersion",
        "functionId"
    ];

    private static readonly HashSet<string> AllowedStatuses =
        new(StringComparer.Ordinal) { "Succeeded", "Failed", "Rejected", "Cancelled" };

    public static string SerializeRequest(
        ValidatedPowerShellRequest request,
        int timeoutMilliseconds)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", PowerShellHostContract.ProtocolVersion);
            writer.WriteString("correlationId", request.CorrelationId);
            writer.WriteString("moduleId", request.Module.Descriptor.ModuleId);
            writer.WriteString("functionId", request.Function.FunctionId);
            writer.WriteStartObject("parameters");
            foreach (var (name, value) in request.Parameters)
            {
                writer.WritePropertyName(name);
                switch (value.Kind)
                {
                    case PowerShellValueKind.String:
                        writer.WriteStringValue(value.StringValue ?? string.Empty);
                        break;
                    case PowerShellValueKind.Integer:
                        writer.WriteNumberValue(value.IntegerValue);
                        break;
                    case PowerShellValueKind.Boolean:
                        writer.WriteBooleanValue(value.BooleanValue);
                        break;
                    default:
                        throw new PowerShellProtocolException("parameter_invalid_type", "The typed parameter kind is unsupported.");
                }
            }

            writer.WriteEndObject();
            writer.WriteNumber("timeoutMs", timeoutMilliseconds);
            writer.WriteEndObject();
        }

        var json = StrictUtf8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
        if (StrictUtf8.GetByteCount(json) > PowerShellHostContract.MaxProtocolLineBytes)
        {
            throw new PowerShellProtocolException("request_too_large", "The request exceeded the protocol line-size limit.");
        }

        return json;
    }

    public static WorkerReadyInfo ParseReadyMessage(string line)
    {
        using var document = ParseDocument(line, "worker_handshake_invalid");
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("worker_handshake_invalid");
        }

        var status = TryGetRawProperty(root, "status");
        if (status is not { ValueKind: JsonValueKind.String })
        {
            throw Invalid("worker_handshake_invalid");
        }

        var statusText = status.Value.GetString();
        if (string.Equals(statusText, "InitFailed", StringComparison.Ordinal))
        {
            var properties = ReadExactProperties(root, InitFailureFields, "worker_handshake_invalid");
            var protocolVersion = GetInt32(properties, "protocolVersion", "worker_handshake_invalid");
            if (protocolVersion != PowerShellHostContract.ProtocolVersion)
            {
                throw new PowerShellProtocolException("protocol_version_mismatch", "The worker protocol version is unsupported.");
            }

            var workerErrorCode = GetString(properties, "errorCode", "worker_handshake_invalid");
            _ = GetSafeMessage(properties, "safeMessage", "worker_handshake_invalid", allowNull: false) ?? string.Empty;
            throw new PowerShellProtocolException(
                IsSafeIdentifier(workerErrorCode) ? workerErrorCode : "worker_start_failed",
                "The PowerShell worker rejected initialization.");
        }

        if (!string.Equals(statusText, "Ready", StringComparison.Ordinal))
        {
            throw Invalid("worker_handshake_invalid");
        }

        var readyProperties = ReadExactProperties(root, ReadyFields, "worker_handshake_invalid");
        var readyProtocol = GetInt32(readyProperties, "protocolVersion", "worker_handshake_invalid");
        if (readyProtocol != PowerShellHostContract.ProtocolVersion)
        {
            throw new PowerShellProtocolException("protocol_version_mismatch", "The worker protocol version is unsupported.");
        }

        var moduleId = GetString(readyProperties, "moduleId", "worker_handshake_invalid");
        var moduleVersion = GetString(readyProperties, "moduleVersion", "worker_handshake_invalid");
        var scriptSha = GetString(readyProperties, "moduleScriptSha256", "worker_handshake_invalid");
        var manifestSha = GetString(readyProperties, "moduleManifestSha256", "worker_handshake_invalid");
        var psVersion = GetString(readyProperties, "psVersion", "worker_handshake_invalid");
        var psEdition = GetString(readyProperties, "psEdition", "worker_handshake_invalid");
        if (!IsSafeIdentifier(moduleId) ||
            !IsSafeVersion(moduleVersion) ||
            !IsSha256(scriptSha) ||
            !IsSha256(manifestSha) ||
            string.IsNullOrWhiteSpace(psVersion) ||
            psVersion.Length > 64 ||
            !IsPrintableText(psVersion) ||
            !IsSafeIdentifier(psEdition))
        {
            throw Invalid("worker_handshake_invalid");
        }

        return new WorkerReadyInfo(moduleId, moduleVersion, scriptSha, manifestSha, psVersion, psEdition);
    }

    public static WorkerResponseInfo ParseResponseMessage(string line)
    {
        using var document = ParseDocument(line, "protocol_invalid");
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("protocol_invalid");
        }

        var properties = ReadExactProperties(root, ResponseFields, "protocol_invalid");
        var schemaVersion = GetInt32(properties, "schemaVersion", "protocol_invalid");
        if (schemaVersion != PowerShellHostContract.ProtocolVersion)
        {
            throw new PowerShellProtocolException("protocol_version_mismatch", "The worker protocol version is unsupported.");
        }

        var correlationId = GetString(properties, "correlationId", "protocol_invalid");
        if (!IsSafeCorrelationId(correlationId))
        {
            throw Invalid("protocol_invalid");
        }

        var status = GetString(properties, "status", "protocol_invalid");
        if (!AllowedStatuses.Contains(status))
        {
            throw Invalid("protocol_invalid");
        }

        var dataElement = properties["data"];
        JsonElement? data = null;
        if (dataElement.ValueKind != JsonValueKind.Null)
        {
            data = dataElement.Clone();
        }

        var warnings = ParseWarnings(properties["warnings"]);
        var errorCode = GetNullableString(properties, "errorCode", "protocol_invalid");
        var safeMessage = GetNullableString(properties, "safeMessage", "protocol_invalid");
        var startedUtcText = GetString(properties, "startedUtc", "protocol_invalid");
        if (!DateTimeOffset.TryParse(startedUtcText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var startedUtc))
        {
            throw Invalid("protocol_invalid");
        }

        var durationMs = GetDouble(properties, "durationMs", "protocol_invalid");
        if (double.IsNaN(durationMs) || double.IsInfinity(durationMs) || durationMs < 0 || durationMs > 3_600_000)
        {
            throw Invalid("protocol_invalid");
        }

        var moduleId = GetString(properties, "moduleId", "protocol_invalid");
        var moduleVersion = GetString(properties, "moduleVersion", "protocol_invalid");
        var functionId = GetString(properties, "functionId", "protocol_invalid");
        if (!IsSafeIdentifier(moduleId) || !IsSafeVersion(moduleVersion) || !IsSafeIdentifier(functionId))
        {
            throw Invalid("protocol_invalid");
        }

        var succeeded = string.Equals(status, "Succeeded", StringComparison.Ordinal);
        if (succeeded)
        {
            if (data is not { ValueKind: JsonValueKind.Object } || errorCode is not null || safeMessage is not null)
            {
                throw Invalid("protocol_invalid");
            }

            return new WorkerResponseInfo(
                correlationId,
                status,
                data,
                warnings,
                null,
                string.Empty,
                startedUtc,
                durationMs,
                moduleId,
                moduleVersion,
                functionId);
        }

        if (data is not null ||
            string.IsNullOrWhiteSpace(errorCode) ||
            !IsSafeIdentifier(errorCode) ||
            string.IsNullOrWhiteSpace(safeMessage) ||
            safeMessage.Length > MaxSafeMessageLength ||
            !IsPrintableText(safeMessage))
        {
            throw Invalid("protocol_invalid");
        }

        return new WorkerResponseInfo(
            correlationId,
            status,
            null,
            warnings,
            errorCode,
            safeMessage,
            startedUtc,
            durationMs,
            moduleId,
            moduleVersion,
            functionId);
    }

    public static string GetHostSafeMessage(string errorCode) => errorCode switch
    {
        "function_failed" => "The approved PowerShell function failed. Diagnostics were redacted.",
        "invalid_output" or "response_too_large" or "output_invalid" =>
            "The approved PowerShell function returned invalid structured output.",
        "child_process_blocked" => "The approved PowerShell function attempted a blocked child-process operation.",
        "network_blocked" => "The approved PowerShell function attempted a blocked network operation.",
        "script_execution_blocked" => "The approved PowerShell function attempted blocked dynamic script execution.",
        "filesystem_write_blocked" => "The approved PowerShell function attempted a blocked filesystem write.",
        "system_change_blocked" => "The approved PowerShell function attempted a blocked system configuration change.",
        "invocation_timeout" => "The PowerShell invocation exceeded its deadline and the worker was recycled.",
        "invocation_cancelled" => "The PowerShell invocation was cancelled and the worker was recycled.",
        "host_stopped" => "The PowerShell host stopped before the invocation completed.",
        "worker_crashed" => "The PowerShell worker stopped unexpectedly and was recycled.",
        "worker_start_failed" or "worker_start_timeout" or "worker_handshake_invalid" =>
            "The PowerShell worker could not be started safely.",
        "worker_integrity_mismatch" => "The PowerShell worker asset failed integrity verification.",
        "module_mismatch" or "module_version_mismatch" or "module_hash_mismatch" =>
            "The PowerShell worker loaded an unexpected or modified module.",
        "powershell_runtime_invalid" or "powershell_version_mismatch" =>
            "The PowerShell worker runtime does not match the approved version policy.",
        "protocol_invalid" or "protocol_version_mismatch" =>
            "The PowerShell worker returned an invalid protocol response.",
        "module_integrity_mismatch" or "module_unavailable" =>
            "The approved PowerShell module failed integrity verification.",
        "module_not_allowed" or "function_not_allowed" => "The requested PowerShell module or function is not approved.",
        "parameter_missing" or "parameter_not_allowed" or "parameter_invalid_type" or
            "parameter_invalid_length" or "parameter_invalid_range" or "parameter_invalid_value" or
            "parameter_invalid_schema" or "parameters_required" or "parameters_limited" =>
            "The typed parameters did not pass validation.",
        "queue_full" => "The PowerShell host queue is at capacity.",
        "circuit_open" or "circuit_half_open" => "The PowerShell host circuit breaker is open.",
        "host_disposed" => "The PowerShell host was disposed and is not available.",
        "host_error" => "The PowerShell host could not complete the invocation safely.",
        "request_invalid" or "request_rejected" or "timeout_invalid" or "correlation_id_invalid" =>
            "The PowerShell request was rejected.",
        "request_too_large" => "The PowerShell request exceeded the protocol size limit.",
        _ when errorCode.StartsWith("parameter_", StringComparison.Ordinal) ||
               errorCode.StartsWith("request_", StringComparison.Ordinal) ||
               errorCode.StartsWith("module_", StringComparison.Ordinal) ||
               errorCode.StartsWith("worker_", StringComparison.Ordinal) ||
               errorCode.StartsWith("powershell_", StringComparison.Ordinal) =>
            "The PowerShell request was rejected or failed safely.",
        _ => "The approved PowerShell function did not complete successfully."
    };

    public static bool IsSafeIdentifier(string? value) =>
        !string.IsNullOrEmpty(value) &&
        value.Length <= PowerShellHostContract.MaxIdentifierLength &&
        !char.IsControl(value[0]) &&
        value[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' &&
        value.All(static character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    public static bool IsSafeCorrelationId(string? value) =>
        !string.IsNullOrEmpty(value) &&
        value.Length <= PowerShellHostContract.MaxCorrelationIdLength &&
        value.All(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or ':' or '-');

    public static bool IsSafeVersion(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 32)
        {
            return false;
        }

        var parts = value.Split('.');
        return parts.Length == 3 && parts.All(static part =>
            part.Length is > 0 and <= 5 && part.All(char.IsAsciiDigit));
    }

    public static bool IsSha256(string? value) =>
        !string.IsNullOrEmpty(value) &&
        value.Length == 64 &&
        value.All(static character => char.IsAsciiHexDigit(character));

    public static JsonDocument ParseDocument(string text, string errorCode)
    {
        try
        {
            return JsonDocument.Parse(text, StrictDocumentOptions);
        }
        catch (JsonException)
        {
            throw Invalid(errorCode);
        }
    }

    public static Dictionary<string, JsonElement> ReadExactProperties(
        JsonElement element,
        IReadOnlyCollection<string> expectedFields,
        string errorCode)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid(errorCode);
        }

        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var expected = new HashSet<string>(expectedFields, StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!expected.Contains(property.Name) || !properties.TryAdd(property.Name, property.Value))
            {
                throw Invalid(errorCode);
            }
        }

        if (properties.Count != expected.Count)
        {
            throw Invalid(errorCode);
        }

        return properties;
    }

    private static JsonElement? TryGetRawProperty(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.Ordinal))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static IReadOnlyList<string> ParseWarnings(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw Invalid("protocol_invalid");
        }

        var warnings = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (warnings.Count >= PowerShellHostContract.MaxWarnings ||
                item.ValueKind != JsonValueKind.String)
            {
                throw Invalid("protocol_invalid");
            }

            var warning = item.GetString();
            if (string.IsNullOrEmpty(warning) ||
                warning.Length > MaxWarningLength ||
                !IsSafeIdentifier(warning))
            {
                throw Invalid("protocol_invalid");
            }

            warnings.Add(warning);
        }

        return warnings;
    }

    private static string GetString(Dictionary<string, JsonElement> properties, string name, string errorCode)
    {
        var value = properties[name];
        if (value.ValueKind != JsonValueKind.String)
        {
            throw Invalid(errorCode);
        }

        return value.GetString() ?? string.Empty;
    }

    private static string? GetNullableString(Dictionary<string, JsonElement> properties, string name, string errorCode)
    {
        var value = properties[name];
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Invalid(errorCode);
        }

        return value.GetString();
    }

    private static string? GetSafeMessage(
        Dictionary<string, JsonElement> properties,
        string name,
        string errorCode,
        bool allowNull)
    {
        var value = GetNullableString(properties, name, errorCode);
        if (value is null)
        {
            if (allowNull)
            {
                return null;
            }

            throw Invalid(errorCode);
        }

        if (value.Length == 0 || value.Length > MaxSafeMessageLength || !IsPrintableText(value))
        {
            throw Invalid(errorCode);
        }

        return value;
    }

    private static int GetInt32(Dictionary<string, JsonElement> properties, string name, string errorCode)
    {
        var value = properties[name];
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
        {
            throw Invalid(errorCode);
        }

        return result;
    }

    private static double GetDouble(Dictionary<string, JsonElement> properties, string name, string errorCode)
    {
        var value = properties[name];
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var result))
        {
            throw Invalid(errorCode);
        }

        return result;
    }

    private static bool IsPrintableText(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    private static PowerShellProtocolException Invalid(string errorCode) =>
        new(errorCode, "The PowerShell worker protocol message was invalid.");
}

