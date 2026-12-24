using NOVA.Contracts.Execution;
using NOVA.Contracts.Windows;

namespace NOVA.Windows.Capabilities;

/// <summary>
/// C# capability implementation binding <c>application.launch</c> to the approved
/// application resolver and typed <see cref="IApplicationLifecycleAdapter"/>. Raw
/// command lines and arguments cannot pass through this bridge.
/// </summary>
public sealed class ApplicationLaunchCapability : ICapabilityImplementation
{
    /// <summary>Capability identifier implemented by this bridge.</summary>
    public const string CapabilityIdValue = "application.launch";

    /// <summary>Capability version implemented by this bridge.</summary>
    public const string CapabilityVersionValue = "1.0.0";

    private readonly IApplicationResolver _resolver;
    private readonly IApplicationLifecycleAdapter _adapter;

    /// <summary>Creates a bridge over an application resolver and lifecycle adapter.</summary>
    /// <param name="resolver">Safe application identifier resolver.</param>
    /// <param name="adapter">Application lifecycle adapter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="resolver"/> or <paramref name="adapter"/> is null.</exception>
    public ApplicationLaunchCapability(
        IApplicationResolver resolver,
        IApplicationLifecycleAdapter adapter)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(adapter);
        _resolver = resolver;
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

        string? application = null;
        foreach (var pair in request.Parameters)
        {
            if (!string.Equals(pair.Key, "application", StringComparison.Ordinal))
            {
                return CapabilityStepResult.Failed(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The capability request contains an unsupported parameter.");
            }

            if (pair.Value is null
                || pair.Value.Kind != PlanParameterKind.String
                || pair.Value.StringValue is null)
            {
                return CapabilityStepResult.Failed(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The application parameter is not valid.");
            }

            application = pair.Value.StringValue;
        }

        if (application is null)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.InvalidRequest,
                "The application parameter is required.");
        }

        var normalizedApplication = WindowsAdapterRules.NormalizeText(application, 1, 100);
        if (normalizedApplication is null)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.InvalidRequest,
                "The application parameter is not valid.");
        }

        ApplicationResolutionResult resolution;
        try
        {
            resolution = _resolver.Resolve(normalizedApplication);
        }
        catch (Exception)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OsError,
                "The application could not be resolved.");
        }

        if (resolution is null)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.NotFound,
                "The application could not be resolved.");
        }

        if (!resolution.IsResolved)
        {
            return CapabilityStepResult.Failed(
                string.IsNullOrWhiteSpace(resolution.ErrorCode)
                    ? WindowsAdapterErrorCodes.NotFound
                    : resolution.ErrorCode,
                CapabilityOutcomeMapper.SanitizeMessage(resolution.Message) is { Length: > 0 } message
                    ? message
                    : "The application is not available.");
        }

        var applicationId = WindowsAdapterRules.NormalizeIdentifier(resolution.ApplicationId);
        var executablePath = WindowsAdapterRules.NormalizeAbsolutePath(
            resolution.ExecutablePath,
            WindowsIntegrationContract.MaxPathLength);
        if (applicationId is null || executablePath is null)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OutputInvalid,
                "The application resolution result is not valid.");
        }

        ApplicationLaunchResult result;
        try
        {
            result = await _adapter
                .LaunchAsync(new ApplicationLaunchRequest(applicationId, executablePath), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return CapabilityStepResult.OutcomeUnknown(
                WindowsAdapterErrorCodes.OutcomeUnknown,
                "The application launch outcome is uncertain.");
        }

        if (result is null)
        {
            return CapabilityStepResult.OutcomeUnknown(
                WindowsAdapterErrorCodes.OutcomeUnknown,
                "The application launch returned no result.");
        }

        if (!result.Outcome.IsSuccess)
        {
            if (result.Outcome.Status == WindowsAdapterStatus.Cancelled && cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return CapabilityOutcomeMapper.MapFailure(result.Outcome, "launch_failed");
        }

        if (!result.Launched)
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.LaunchFailed,
                "The application launch was not accepted.");
        }

        var resultId = WindowsAdapterRules.NormalizeIdentifier(result.ApplicationId);
        if (resultId is null
            || !string.Equals(resultId, applicationId, StringComparison.Ordinal))
        {
            return CapabilityStepResult.Failed(
                WindowsAdapterErrorCodes.OutputInvalid,
                "The application launch result does not match the resolved application.");
        }

        return CapabilityStepResult.Succeeded(
            new Dictionary<string, PlanParameterValue>(StringComparer.Ordinal)
            {
                ["launched"] = PlanParameterValue.FromBoolean(true),
                ["application"] = PlanParameterValue.FromString(resultId)
            },
            "The application launch was accepted.");
    }
}
