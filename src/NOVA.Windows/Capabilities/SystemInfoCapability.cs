using NOVA.Contracts.Execution;
using NOVA.Contracts.Windows;

namespace NOVA.Windows.Capabilities;

/// <summary>
/// C# capability implementation binding <c>system.info.read</c> to the typed
/// <see cref="ISystemInfoAdapter"/>. Outputs are bounded, typed and verified by the
/// executor; authorization and validation always occur before this bridge runs.
/// </summary>
public sealed class SystemInfoCapability : ICapabilityImplementation
{
    /// <summary>Capability identifier implemented by this bridge.</summary>
    public const string CapabilityIdValue = "system.info.read";

    /// <summary>Capability version implemented by this bridge.</summary>
    public const string CapabilityVersionValue = "1.0.0";

    private readonly ISystemInfoAdapter _adapter;

    /// <summary>Creates a bridge over a read-only system information adapter.</summary>
    /// <param name="adapter">System information adapter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="adapter"/> is null.</exception>
    public SystemInfoCapability(ISystemInfoAdapter adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        _adapter = adapter;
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
                WindowsAdapterErrorCodes.InvalidRequest,
                "The capability request does not match this implementation.");
        }

        var includeArchitecture = false;
        foreach (var pair in request.Parameters)
        {
            if (!string.Equals(pair.Key, "includeArchitecture", StringComparison.Ordinal))
            {
                return CapabilityStepResult.Failed(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The capability request contains an unsupported parameter.");
            }

            if (pair.Value is null
                || pair.Value.Kind != PlanParameterKind.Boolean
                || pair.Value.BooleanValue is null)
            {
                return CapabilityStepResult.Failed(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The includeArchitecture parameter is not valid.");
            }

            includeArchitecture = pair.Value.BooleanValue.Value;
        }

        SystemInfoResult result;
        try
        {
            result = await _adapter
                .ReadAsync(new SystemInfoRequest(includeArchitecture), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OsError,
                "System information could not be read.");
        }

        if (result is null)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OutputInvalid,
                "The system information adapter returned no result.");
        }

        if (!result.Outcome.IsSuccess)
        {
            return MapOutcome(result.Outcome, "os_error", cancellationToken);
        }

        var osVersion = CapabilityOutcomeMapper.SanitizeMessage(result.OsVersion);
        var platform = CapabilityOutcomeMapper.SanitizeMessage(result.Platform);
        if (osVersion.Length == 0 || platform.Length == 0)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OutputInvalid,
                "The system information result is missing required fields.");
        }

        var outputs = new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal)
        {
            ["osVersion"] = PlanParameterValue.FromString(osVersion),
            ["platform"] = PlanParameterValue.FromString(platform)
        };

        var architecture = CapabilityOutcomeMapper.SanitizeMessage(result.Architecture);
        if (includeArchitecture && architecture.Length == 0)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OutputInvalid,
                "The requested architecture field is missing from the result.");
        }

        if (architecture.Length > 0)
        {
            outputs["architecture"] = PlanParameterValue.FromString(architecture);
        }

        return CapabilityStepResult.Succeeded(outputs, "System information was read.");
    }

    private static CapabilityStepResult MapOutcome(
        WindowsAdapterOutcome outcome,
        string fallbackCode,
        CancellationToken cancellationToken)
    {
        if (outcome.Status == WindowsAdapterStatus.Cancelled && cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (outcome.Status == WindowsAdapterStatus.TimedOut && cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        return CapabilityOutcomeMapper.MapFailure(outcome, fallbackCode);
    }
}
