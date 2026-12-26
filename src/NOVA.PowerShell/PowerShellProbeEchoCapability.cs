using System.Text.Json;
using System.Text.RegularExpressions;
using NOVA.Contracts.Automation;
using NOVA.Contracts.Execution;

namespace NOVA.PowerShell;

/// <summary>
/// Capability bridge binding <c>host.probe.echo</c> to the approved packaged
/// <c>Get-NovaHostProbeEcho</c> function through the typed PowerShell host protocol.
/// It validates typed request parameters, verifies the host result identity and
/// structured echo output, and maps every failure or uncertain outcome without
/// exposing raw diagnostics. Authorization and plan validation always run before
/// this bridge is invoked.
/// </summary>
public sealed class PowerShellProbeEchoCapability : ICapabilityImplementation, IAsyncDisposable
{
    /// <summary>Capability identifier implemented by this bridge.</summary>
    public const string CapabilityIdValue = "host.probe.echo";

    /// <summary>Capability version implemented by this bridge.</summary>
    public const string CapabilityVersionValue = "1.0.0";

    private const string ApprovedModuleId = PowerShellHostAssets.PackagedProbeModuleId;
    private const string ApprovedModuleVersion = PowerShellHostAssets.PackagedProbeModuleVersion;
    private const string ApprovedFunctionId = "Get-NovaHostProbeEcho";
    private const int MinTextLength = 1;
    private const int MaxTextLength = 512;
    private const int MinRepeat = 1;
    private const int MaxRepeat = 5;
    private const int DefaultRepeat = 1;
    private const int ExpectedSchemaVersion = 1;
    private const int MaxSafeCodeLength = 64;
    private const int MaxSafeMessageLength = 240;
    private const string InvalidRequestCode = "invalid_request";
    private const string HostUnavailableCode = "powershell_host_unavailable";
    private const string HostResultInvalidCode = "powershell_host_result_invalid";
    private const string HostFailedCode = "powershell_host_failed";

    private static readonly Regex SafeCorrelationPattern = new(
        "^[A-Za-z0-9._:-]{1,64}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex SafeCodePattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$",
        RegexOptions.CultureInvariant);

    private readonly IPowerShellHost? _injectedHost;
    private readonly Func<IPowerShellHost>? _hostFactory;
    private readonly bool _ownsCreatedHost;
    private readonly object _hostSync = new();
    private IPowerShellHost? _createdHost;
    private int _disposed;

    /// <summary>Creates a bridge over an already-created PowerShell host.</summary>
    /// <param name="host">PowerShell host used for approved probe invocations; it remains caller-owned.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public PowerShellProbeEchoCapability(IPowerShellHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _injectedHost = host;
        _ownsCreatedHost = false;
    }

    /// <summary>
    /// Creates a bridge that lazily creates its PowerShell host on first invocation so
    /// application startup does not require an installed or configured runtime.
    /// </summary>
    /// <param name="hostFactory">Factory that creates the host on first use; the bridge owns and disposes it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hostFactory"/> is null.</exception>
    public PowerShellProbeEchoCapability(Func<IPowerShellHost> hostFactory)
    {
        ArgumentNullException.ThrowIfNull(hostFactory);
        _hostFactory = hostFactory;
        _ownsCreatedHost = true;
    }

    /// <inheritdoc />
    public string CapabilityId => CapabilityIdValue;

    /// <inheritdoc />
    public string CapabilityVersion => CapabilityVersionValue;

    /// <inheritdoc />
    public async Task<CapabilityStepResult> ExecuteAsync(
        CapabilityStepRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!string.Equals(request.CapabilityId, CapabilityIdValue, StringComparison.Ordinal)
            || !string.Equals(request.CapabilityVersion, CapabilityVersionValue, StringComparison.Ordinal))
        {
            return CapabilityStepResult.Failed(
                InvalidRequestCode,
                "The capability request does not match this implementation.");
        }

        if (!TryMapParameters(request.Parameters, out var parameters, out var inputText, out var repeat))
        {
            return CapabilityStepResult.Failed(
                InvalidRequestCode,
                "The capability request contains invalid parameters.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return CapabilityStepResult.Failed(
                HostUnavailableCode,
                "The PowerShell automation host is not available.");
        }

        IPowerShellHost? host;
        try
        {
            host = ResolveHost();
        }
        catch (Exception)
        {
            return CapabilityStepResult.Failed(
                HostUnavailableCode,
                "The PowerShell automation host is not available.");
        }

        if (host is null)
        {
            return CapabilityStepResult.Failed(
                HostUnavailableCode,
                "The PowerShell automation host is not available.");
        }

        var correlationId = NormalizeCorrelationId(request.CorrelationId);
        PowerShellInvocationResult? result;
        try
        {
            result = await host.InvokeAsync(
                new PowerShellInvocationRequest(
                    ApprovedModuleId,
                    ApprovedFunctionId,
                    parameters,
                    TimeoutMilliseconds: null,
                    CorrelationId: correlationId),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return CapabilityStepResult.Failed(
                HostFailedCode,
                "The PowerShell host invocation failed. Diagnostics were redacted.");
        }

        if (result is null)
        {
            return CapabilityStepResult.Failed(
                HostResultInvalidCode,
                "The PowerShell host returned no result.");
        }

        if (!HasExpectedIdentity(result, correlationId))
        {
            return result.OutcomeUncertain
                ? CapabilityStepResult.OutcomeUnknown(
                    HostResultInvalidCode,
                    "The PowerShell host returned an invalid result.")
                : CapabilityStepResult.Failed(
                    HostResultInvalidCode,
                    "The PowerShell host returned an invalid result.");
        }

        switch (result.Status)
        {
            case PowerShellInvocationStatus.Succeeded:
                if (!TryReadEchoOutputs(result.Data, inputText, repeat, out var outputs))
                {
                    return CapabilityStepResult.Failed(
                        HostResultInvalidCode,
                        "The PowerShell host probe returned an invalid structured result.");
                }

                return CapabilityStepResult.Succeeded(
                    outputs,
                    "The approved PowerShell host probe completed.");
            case PowerShellInvocationStatus.Rejected:
                return CapabilityStepResult.Failed(
                    SafeCode(result.ErrorCode, "host_rejected"),
                    SafeMessage(result.SafeMessage, "The PowerShell host rejected the probe invocation."));
            case PowerShellInvocationStatus.Failed:
                return MapOutcome(
                    result,
                    "host_failed",
                    "The PowerShell host probe failed. Diagnostics were redacted.");
            case PowerShellInvocationStatus.Cancelled:
                if (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                return MapOutcome(
                    result,
                    "invocation_cancelled",
                    "The PowerShell host probe was cancelled.");
            case PowerShellInvocationStatus.TimedOut:
                return MapOutcome(
                    result,
                    "invocation_timeout",
                    "The PowerShell host probe exceeded its deadline.");
            default:
                return result.OutcomeUncertain
                    ? CapabilityStepResult.OutcomeUnknown(
                        HostResultInvalidCode,
                        "The PowerShell host returned an unsupported status.")
                    : CapabilityStepResult.Failed(
                        HostResultInvalidCode,
                        "The PowerShell host returned an unsupported status.");
        }
    }

    /// <summary>
    /// Disposes the lazily created host owned by this bridge, if any. Injected hosts
    /// remain owned by the caller and are not disposed.
    /// </summary>
    /// <returns>Disposal task.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        IPowerShellHost? created;
        lock (_hostSync)
        {
            created = _createdHost;
            _createdHost = null;
        }

        if (!_ownsCreatedHost || created is null)
        {
            return;
        }

        try
        {
            await created.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Host disposal is best effort and must never surface raw diagnostics.
        }
    }

    private IPowerShellHost? ResolveHost()
    {
        if (_injectedHost is not null)
        {
            return _injectedHost;
        }

        lock (_hostSync)
        {
            if (_createdHost is not null)
            {
                return _createdHost;
            }

            if (Volatile.Read(ref _disposed) != 0)
            {
                return null;
            }

            var created = _hostFactory!();
            if (created is null)
            {
                return null;
            }

            if (Volatile.Read(ref _disposed) != 0)
            {
                created.DisposeAsync().AsTask().GetAwaiter().GetResult();
                return null;
            }

            _createdHost = created;
            return created;
        }
    }

    private static CapabilityStepResult MapOutcome(
        PowerShellInvocationResult result,
        string fallbackCode,
        string fallbackMessage)
    {
        var code = SafeCode(result.ErrorCode, fallbackCode);
        var message = SafeMessage(result.SafeMessage, fallbackMessage);
        return result.OutcomeUncertain
            ? CapabilityStepResult.OutcomeUnknown(code, message)
            : CapabilityStepResult.Failed(code, message);
    }

    private static bool HasExpectedIdentity(
        PowerShellInvocationResult result,
        string correlationId) =>
        string.Equals(result.SchemaVersion, PowerShellHostContract.CurrentSchemaVersion, StringComparison.Ordinal)
        && string.Equals(result.CorrelationId, correlationId, StringComparison.Ordinal)
        && string.Equals(result.ModuleId, ApprovedModuleId, StringComparison.Ordinal)
        && string.Equals(result.ModuleVersion, ApprovedModuleVersion, StringComparison.Ordinal)
        && string.Equals(result.FunctionId, ApprovedFunctionId, StringComparison.Ordinal);

    private static bool TryMapParameters(
        IReadOnlyDictionary<string, PlanParameterValue>? source,
        out Dictionary<string, PowerShellParameterValue> mapped,
        out string text,
        out int repeat)
    {
        mapped = new Dictionary<string, PowerShellParameterValue>(StringComparer.Ordinal);
        text = string.Empty;
        repeat = DefaultRepeat;

        if (source is null)
        {
            return false;
        }

        string? capturedText = null;
        var capturedRepeat = DefaultRepeat;
        var hasRepeat = false;
        foreach (var pair in source)
        {
            var value = pair.Value;
            if (value is null)
            {
                return false;
            }

            if (string.Equals(pair.Key, "text", StringComparison.Ordinal))
            {
                if (capturedText is not null
                    || value.Kind != PlanParameterKind.String
                    || value.StringValue is null
                    || value.StringValue.Length < MinTextLength
                    || value.StringValue.Length > MaxTextLength)
                {
                    return false;
                }

                capturedText = value.StringValue;
            }
            else if (string.Equals(pair.Key, "repeat", StringComparison.Ordinal))
            {
                if (hasRepeat
                    || value.Kind != PlanParameterKind.Integer
                    || value.IntegerValue is not int repeatValue
                    || repeatValue < MinRepeat
                    || repeatValue > MaxRepeat)
                {
                    return false;
                }

                hasRepeat = true;
                capturedRepeat = repeatValue;
            }
            else
            {
                return false;
            }
        }

        if (capturedText is null)
        {
            return false;
        }

        mapped["Text"] = PowerShellParameterValue.FromString(capturedText);
        if (hasRepeat)
        {
            mapped["Repeat"] = PowerShellParameterValue.FromInteger(capturedRepeat);
        }

        text = capturedText;
        repeat = capturedRepeat;
        return true;
    }

    private static bool TryReadEchoOutputs(
        JsonElement? data,
        string inputText,
        int expectedRepeat,
        out IReadOnlyDictionary<string, PlanParameterValue> outputs)
    {
        outputs = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal);
        if (data is not { ValueKind: JsonValueKind.Object } root)
        {
            return false;
        }

        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!properties.TryAdd(property.Name, property.Value))
            {
                return false;
            }
        }

        if (properties.Count != 4
            || !properties.TryGetValue("schemaVersion", out var schemaElement)
            || !properties.TryGetValue("text", out var textElement)
            || !properties.TryGetValue("repeat", out var repeatElement)
            || !properties.TryGetValue("length", out var lengthElement))
        {
            return false;
        }

        if (schemaElement.ValueKind != JsonValueKind.Number
            || !schemaElement.TryGetInt32(out var schemaVersion)
            || schemaVersion != ExpectedSchemaVersion)
        {
            return false;
        }

        if (textElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var echoedText = textElement.GetString();
        var expectedText = inputText.Trim();
        if (echoedText is null
            || echoedText.Length == 0
            || echoedText.Length > MaxTextLength
            || expectedText.Length == 0
            || !string.Equals(echoedText, expectedText, StringComparison.Ordinal))
        {
            return false;
        }

        if (repeatElement.ValueKind != JsonValueKind.Number
            || !repeatElement.TryGetInt32(out var echoedRepeat)
            || echoedRepeat != expectedRepeat)
        {
            return false;
        }

        if (lengthElement.ValueKind != JsonValueKind.Number
            || !lengthElement.TryGetInt32(out var echoedLength)
            || echoedLength != echoedText.Length * echoedRepeat)
        {
            return false;
        }

        outputs = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal)
        {
            ["schemaVersion"] = PlanParameterValue.FromInteger(schemaVersion),
            ["text"] = PlanParameterValue.FromString(echoedText),
            ["repeat"] = PlanParameterValue.FromInteger(echoedRepeat),
            ["length"] = PlanParameterValue.FromInteger(echoedLength)
        };
        return true;
    }

    private static string NormalizeCorrelationId(string? correlationId)
    {
        if (!string.IsNullOrEmpty(correlationId)
            && SafeCorrelationPattern.IsMatch(correlationId))
        {
            return correlationId;
        }

        return Guid.NewGuid().ToString("N");
    }

    private static string SafeCode(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= MaxSafeCodeLength && SafeCodePattern.IsMatch(trimmed)
            ? trimmed
            : fallback;
    }

    private static string SafeMessage(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var characters = new List<char>(Math.Min(value.Length, MaxSafeMessageLength));
        foreach (var character in value)
        {
            if (characters.Count >= MaxSafeMessageLength)
            {
                break;
            }

            characters.Add(char.IsControl(character) ? ' ' : character);
        }

        var sanitized = new string(characters.ToArray()).Trim();
        return sanitized.Length == 0 ? fallback : sanitized;
    }
}
