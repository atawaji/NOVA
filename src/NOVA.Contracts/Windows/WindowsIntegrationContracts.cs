using NOVA.Contracts.Capabilities;

namespace NOVA.Contracts.Windows;

/// <summary>Version constants and safety bounds for the typed Windows integration contracts.</summary>
public static class WindowsIntegrationContract
{
    /// <summary>Schema version stamped on Windows integration reports and DTOs.</summary>
    public const string CurrentSchemaVersion = "1";

    /// <summary>Maximum character length of an application display identifier.</summary>
    public const int MaxIdentifierLength = 100;

    /// <summary>Maximum character length of a canonical filesystem path accepted by an adapter.</summary>
    public const int MaxPathLength = 260;

    /// <summary>Maximum character length of a notification title.</summary>
    public const int MaxNotificationTitleLength = 64;

    /// <summary>Maximum character length of a notification body.</summary>
    public const int MaxNotificationBodyLength = 256;

    /// <summary>Maximum character length of a safe adapter message.</summary>
    public const int MaxSafeMessageLength = 240;

    /// <summary>Minimum Windows 10 build declared as the compatibility floor for built-in capabilities.</summary>
    public const int MinimumSupportedBuild = 17763;
}

/// <summary>Stable error and reason codes returned by Windows integration adapters.</summary>
public static class WindowsAdapterErrorCodes
{
    /// <summary>The request was missing required fields or contained invalid values.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>The operating system or API is not supported.</summary>
    public const string NotSupported = "not_supported";

    /// <summary>The host is not running on Windows.</summary>
    public const string UnsupportedPlatform = "unsupported_platform";

    /// <summary>The Windows build is below the supported compatibility floor.</summary>
    public const string UnsupportedOsVersion = "unsupported_os_version";

    /// <summary>The process architecture is not supported.</summary>
    public const string UnsupportedArchitecture = "unsupported_architecture";

    /// <summary>A required Windows API is not available on this host.</summary>
    public const string ApiUnavailable = "api_unavailable";

    /// <summary>The caller is not authorized for the operation.</summary>
    public const string PermissionDenied = "permission_denied";

    /// <summary>The operation was cancelled before completion.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The operation exceeded its deadline.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>The requested item or target was not found.</summary>
    public const string NotFound = "not_found";

    /// <summary>A filesystem path is outside the approved user locations for the operation.</summary>
    public const string PathNotAllowed = "path_not_allowed";

    /// <summary>The target could not be launched.</summary>
    public const string LaunchFailed = "launch_failed";

    /// <summary>The notification could not be presented.</summary>
    public const string NotificationFailed = "notification_failed";

    /// <summary>The shell operation could not be completed.</summary>
    public const string ShellFailed = "shell_failed";

    /// <summary>An unexpected operating system or adapter error occurred.</summary>
    public const string OsError = "os_error";

    /// <summary>The operation may have produced side effects and its final outcome is uncertain.</summary>
    public const string OutcomeUnknown = "outcome_unknown";

    /// <summary>A structured adapter result did not match its declared contract.</summary>
    public const string OutputInvalid = "output_invalid";
}

/// <summary>Logical Windows integration feature identifiers used by OS capability detection.</summary>
public static class WindowsFeatureIds
{
    /// <summary>Read-only operating system and architecture information.</summary>
    public const string SystemInfo = "windows.system.info";

    /// <summary>Application lifecycle launch adapter.</summary>
    public const string ApplicationLaunch = "windows.applications.launch";

    /// <summary>Known-folder and shell integration adapter.</summary>
    public const string ShellIntegration = "windows.shell.integration";

    /// <summary>Local notification adapter.</summary>
    public const string Notifications = "windows.notifications";
}

/// <summary>Typed outcome status shared by Windows integration adapters.</summary>
public enum WindowsAdapterStatus
{
    /// <summary>The operation completed and returned a verified result.</summary>
    Succeeded,

    /// <summary>The operation failed without uncertain side effects.</summary>
    Failed,

    /// <summary>The host or requested API is not supported.</summary>
    Unsupported,

    /// <summary>The operation was cancelled before completion.</summary>
    Cancelled,

    /// <summary>The operation exceeded its deadline before completion.</summary>
    TimedOut,

    /// <summary>The operation may have produced side effects and its final outcome is uncertain.</summary>
    OutcomeUnknown
}

/// <summary>
/// Consistent, privacy-safe outcome record returned by every Windows adapter. Messages
/// are bounded and never echo raw paths, user content or exception details.
/// </summary>
public sealed record WindowsAdapterOutcome
{
    /// <summary>Typed outcome status.</summary>
    public required WindowsAdapterStatus Status { get; init; }

    /// <summary>Stable machine-readable error code when not successful.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Short safe summary for display or diagnostics.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>True only when the status is <see cref="WindowsAdapterStatus.Succeeded"/>.</summary>
    public bool IsSuccess => Status == WindowsAdapterStatus.Succeeded;

    /// <summary>Creates a successful outcome.</summary>
    /// <param name="message">Short safe summary.</param>
    /// <returns>Successful outcome.</returns>
    public static WindowsAdapterOutcome Success(string message) =>
        new()
        {
            Status = WindowsAdapterStatus.Succeeded,
            Message = NormalizeMessage(message, "The operation completed.")
        };

    /// <summary>Creates a known failure outcome.</summary>
    /// <param name="errorCode">Stable error code.</param>
    /// <param name="message">Short safe summary.</param>
    /// <returns>Failed outcome.</returns>
    public static WindowsAdapterOutcome Failure(string errorCode, string message) =>
        new()
        {
            Status = WindowsAdapterStatus.Failed,
            ErrorCode = NormalizeCode(errorCode, WindowsAdapterErrorCodes.OsError),
            Message = NormalizeMessage(message, "The operation failed.")
        };

    /// <summary>Creates an unsupported outcome.</summary>
    /// <param name="errorCode">Stable reason code.</param>
    /// <param name="message">Short safe summary.</param>
    /// <returns>Unsupported outcome.</returns>
    public static WindowsAdapterOutcome Unsupported(string? errorCode, string message) =>
        new()
        {
            Status = WindowsAdapterStatus.Unsupported,
            ErrorCode = NormalizeCode(errorCode, WindowsAdapterErrorCodes.NotSupported),
            Message = NormalizeMessage(message, "The operation is not supported on this host.")
        };

    /// <summary>Creates a cancelled outcome.</summary>
    /// <param name="message">Short safe summary.</param>
    /// <returns>Cancelled outcome.</returns>
    public static WindowsAdapterOutcome Cancelled(string message = "The operation was cancelled.") =>
        new()
        {
            Status = WindowsAdapterStatus.Cancelled,
            ErrorCode = WindowsAdapterErrorCodes.Cancelled,
            Message = NormalizeMessage(message, "The operation was cancelled.")
        };

    /// <summary>Creates a timed-out outcome.</summary>
    /// <param name="message">Short safe summary.</param>
    /// <returns>Timed-out outcome.</returns>
    public static WindowsAdapterOutcome TimedOut(string message = "The operation timed out.") =>
        new()
        {
            Status = WindowsAdapterStatus.TimedOut,
            ErrorCode = WindowsAdapterErrorCodes.TimedOut,
            Message = NormalizeMessage(message, "The operation timed out.")
        };

    /// <summary>Creates an uncertain-outcome result.</summary>
    /// <param name="errorCode">Stable error code.</param>
    /// <param name="message">Short safe summary.</param>
    /// <returns>Uncertain-outcome result.</returns>
    public static WindowsAdapterOutcome Uncertain(string? errorCode, string message) =>
        new()
        {
            Status = WindowsAdapterStatus.OutcomeUnknown,
            ErrorCode = NormalizeCode(errorCode, WindowsAdapterErrorCodes.OutcomeUnknown),
            Message = NormalizeMessage(message, "The operation outcome is uncertain.")
        };

    private static string NormalizeCode(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 64)
        {
            return fallback;
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character)
                && character is not '_' and not '.' and not '-')
            {
                return fallback;
            }
        }

        return trimmed;
    }

    private static string NormalizeMessage(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var characters = new List<char>(Math.Min(value.Length, WindowsIntegrationContract.MaxSafeMessageLength));
        foreach (var character in value)
        {
            if (characters.Count >= WindowsIntegrationContract.MaxSafeMessageLength)
            {
                break;
            }

            characters.Add(char.IsControl(character) ? ' ' : character);
        }

        var normalized = new string(characters.ToArray()).Trim();
        return normalized.Length == 0 ? fallback : normalized;
    }
}

/// <summary>Request for read-only system information.</summary>
/// <param name="IncludeArchitecture">Whether to include the process architecture in the result.</param>
public sealed record SystemInfoRequest(bool IncludeArchitecture = false);

/// <summary>Result returned by the system information adapter.</summary>
public sealed record SystemInfoResult
{
    /// <summary>Consistent adapter outcome.</summary>
    public required WindowsAdapterOutcome Outcome { get; init; }

    /// <summary>Operating system version text when successful.</summary>
    public string? OsVersion { get; init; }

    /// <summary>Operating system platform name when successful.</summary>
    public string? Platform { get; init; }

    /// <summary>Process architecture when requested and successful.</summary>
    public string? Architecture { get; init; }
}

/// <summary>
/// Request to launch one already-resolved executable target. Raw command lines,
/// arguments and script fragments are intentionally not representable.
/// </summary>
/// <param name="ApplicationId">Safe display identifier returned in the result.</param>
/// <param name="ExecutablePath">Absolute path to an existing Windows executable file.</param>
public sealed record ApplicationLaunchRequest(string ApplicationId, string ExecutablePath);

/// <summary>Result returned by the application lifecycle adapter.</summary>
public sealed record ApplicationLaunchResult
{
    /// <summary>Consistent adapter outcome.</summary>
    public required WindowsAdapterOutcome Outcome { get; init; }

    /// <summary>True only when a process start was accepted.</summary>
    public bool Launched { get; init; }

    /// <summary>Safe application identifier from the request when available.</summary>
    public string? ApplicationId { get; init; }
}

/// <summary>Known user shell folders exposed through the bounded shell integration adapter.</summary>
public enum WindowsKnownFolder
{
    /// <summary>The user's desktop folder.</summary>
    Desktop,

    /// <summary>The user's documents folder.</summary>
    Documents,

    /// <summary>The user's pictures folder.</summary>
    Pictures,

    /// <summary>The user's music folder.</summary>
    Music,

    /// <summary>The user's videos folder.</summary>
    Videos
}

/// <summary>Request to resolve one known user folder path.</summary>
/// <param name="Folder">Known folder to resolve.</param>
public sealed record KnownFolderRequest(WindowsKnownFolder Folder);

/// <summary>Result of resolving one known user folder.</summary>
public sealed record KnownFolderResult
{
    /// <summary>Consistent adapter outcome.</summary>
    public required WindowsAdapterOutcome Outcome { get; init; }

    /// <summary>Requested known folder.</summary>
    public WindowsKnownFolder Folder { get; init; }

    /// <summary>Resolved absolute folder path when successful; never logged by the adapter.</summary>
    public string? Path { get; init; }
}

/// <summary>Request to open one folder inside an approved user location in the shell.</summary>
/// <param name="FolderPath">Absolute path inside a known user folder.</param>
public sealed record ShellOpenFolderRequest(string FolderPath);

/// <summary>Result of opening a folder in the shell.</summary>
public sealed record ShellFolderOpenResult
{
    /// <summary>Consistent adapter outcome.</summary>
    public required WindowsAdapterOutcome Outcome { get; init; }

    /// <summary>True when the shell accepted the open request without a known failure.</summary>
    public bool Opened { get; init; }
}

/// <summary>Request to show one bounded local notification.</summary>
/// <param name="Title">Notification title bounded by the integration contract.</param>
/// <param name="Body">Notification body bounded by the integration contract.</param>
public sealed record NotificationRequest(string Title, string Body);

/// <summary>Result returned by the notification adapter.</summary>
public sealed record NotificationResult
{
    /// <summary>Consistent adapter outcome.</summary>
    public required WindowsAdapterOutcome Outcome { get; init; }

    /// <summary>True when the notification was accepted for presentation.</summary>
    public bool Accepted { get; init; }
}

/// <summary>Availability of one Windows integration feature on the current host.</summary>
/// <param name="FeatureId">Logical feature identifier from <see cref="WindowsFeatureIds"/>.</param>
/// <param name="IsSupported">True when the host platform and API support the feature.</param>
/// <param name="ReasonCode">Stable reason code when not supported.</param>
/// <param name="Message">Short safe explanation.</param>
public sealed record WindowsFeatureAvailability(
    string FeatureId,
    bool IsSupported,
    string? ReasonCode,
    string Message);

/// <summary>Versioned OS capability detection report for the Windows integration layer.</summary>
public sealed record OperatingSystemCapabilityReport
{
    /// <summary>Schema version of this report.</summary>
    public required string SchemaVersion { get; init; }

    /// <summary>True when the current host is Windows.</summary>
    public required bool IsWindows { get; init; }

    /// <summary>Detected operating system version.</summary>
    public required Version OsVersion { get; init; }

    /// <summary>Detected process architecture.</summary>
    public required CapabilityArchitecture Architecture { get; init; }

    /// <summary>True when the host meets the Windows build compatibility floor.</summary>
    public required bool MeetsMinimumVersion { get; init; }

    /// <summary>Per-feature availability entries in stable order.</summary>
    public required IReadOnlyList<WindowsFeatureAvailability> Features { get; init; }

    /// <summary>Overall base platform reason code when the host cannot run Windows features.</summary>
    public string? ReasonCode { get; init; }

    /// <summary>Finds the availability entry for a feature identifier when present.</summary>
    /// <param name="featureId">Logical feature identifier.</param>
    /// <returns>The availability entry, or <see langword="null"/> when unknown.</returns>
    public WindowsFeatureAvailability? FindFeature(string featureId) =>
        Features.FirstOrDefault(feature =>
            string.Equals(feature.FeatureId, featureId, StringComparison.Ordinal));

    /// <summary>Returns whether a feature is reported as supported.</summary>
    /// <param name="featureId">Logical feature identifier.</param>
    /// <returns>True only when a matching availability entry is supported.</returns>
    public bool IsFeatureSupported(string featureId) =>
        FindFeature(featureId)?.IsSupported == true;
}

/// <summary>Typed read-only system information adapter port.</summary>
public interface ISystemInfoAdapter
{
    /// <summary>Reads bounded, privacy-safe operating system information.</summary>
    /// <param name="request">System information request.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Typed adapter result; failures and cancellation are returned rather than thrown.</returns>
    Task<SystemInfoResult> ReadAsync(SystemInfoRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Typed application lifecycle adapter port for resolved executable targets.</summary>
public interface IApplicationLifecycleAdapter
{
    /// <summary>Launches one validated executable target without command-line arguments.</summary>
    /// <param name="request">Application launch request.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Typed adapter result; failures and cancellation are returned rather than thrown.</returns>
    Task<ApplicationLaunchResult> LaunchAsync(ApplicationLaunchRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Typed shell integration adapter port for bounded known-folder operations.</summary>
public interface IShellIntegrationAdapter
{
    /// <summary>Resolves one known user folder path.</summary>
    /// <param name="request">Known-folder request.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Typed adapter result; failures and cancellation are returned rather than thrown.</returns>
    Task<KnownFolderResult> GetKnownFolderAsync(KnownFolderRequest request, CancellationToken cancellationToken = default);

    /// <summary>Opens one existing folder inside an approved known user location.</summary>
    /// <param name="request">Folder open request.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Typed adapter result; failures and cancellation are returned rather than thrown.</returns>
    Task<ShellFolderOpenResult> OpenFolderAsync(ShellOpenFolderRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Typed local notification adapter port.</summary>
public interface INotificationAdapter
{
    /// <summary>Shows one bounded local notification with minimal content.</summary>
    /// <param name="request">Notification request.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Typed adapter result; failures and cancellation are returned rather than thrown.</returns>
    Task<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default);
}

/// <summary>OS capability detection port for the Windows integration layer.</summary>
public interface IOperatingSystemCapabilityDetector
{
    /// <summary>Detects supported Windows integration features on the current host.</summary>
    /// <returns>Versioned capability report.</returns>
    OperatingSystemCapabilityReport Detect();
}
