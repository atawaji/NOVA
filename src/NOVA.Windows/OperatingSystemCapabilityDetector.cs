using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Windows;

namespace NOVA.Windows;

/// <summary>
/// Detects which Windows integration features are available on the current host
/// without invoking any native side effect. The report is bounded, versioned and
/// suitable for display or diagnostics.
/// </summary>
public sealed class OperatingSystemCapabilityDetector : IOperatingSystemCapabilityDetector
{
    private readonly IWindowsPlatformProbe _probe;

    /// <summary>Creates a detector over the current process host.</summary>
    public OperatingSystemCapabilityDetector()
        : this(new DefaultWindowsPlatformProbe())
    {
    }

    internal OperatingSystemCapabilityDetector(IWindowsPlatformProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
    }

    /// <inheritdoc />
    public OperatingSystemCapabilityReport Detect()
    {
        var isWindows = _probe.IsWindows;
        var version = _probe.OsVersion ?? new Version(0, 0);
        var architecture = _probe.Architecture;
        var meetsMinimumVersion = isWindows && WindowsAdapterRules.MeetsMinimumVersion(version);

        string? baseReason = null;
        if (!isWindows)
        {
            baseReason = WindowsAdapterErrorCodes.UnsupportedPlatform;
        }
        else if (!meetsMinimumVersion)
        {
            baseReason = WindowsAdapterErrorCodes.UnsupportedOsVersion;
        }
        else if (architecture != CapabilityArchitecture.X64)
        {
            baseReason = WindowsAdapterErrorCodes.UnsupportedArchitecture;
        }

        var features = new[]
        {
            CreateFeature(WindowsFeatureIds.SystemInfo, baseReason),
            CreateFeature(WindowsFeatureIds.ApplicationLaunch, baseReason),
            CreateFeature(WindowsFeatureIds.ShellIntegration, baseReason),
            CreateNotificationFeature(baseReason, _probe.IsNotificationApiAvailable)
        };

        return new OperatingSystemCapabilityReport
        {
            SchemaVersion = WindowsIntegrationContract.CurrentSchemaVersion,
            IsWindows = isWindows,
            OsVersion = version,
            Architecture = architecture,
            MeetsMinimumVersion = meetsMinimumVersion,
            Features = features,
            ReasonCode = baseReason
        };
    }

    private static WindowsFeatureAvailability CreateFeature(string featureId, string? baseReason) =>
        baseReason is null
            ? new WindowsFeatureAvailability(
                featureId,
                IsSupported: true,
                null,
                "The feature is available on this Windows host.")
            : new WindowsFeatureAvailability(
                featureId,
                IsSupported: false,
                baseReason,
                MessageForReason(baseReason));

    private static WindowsFeatureAvailability CreateNotificationFeature(
        string? baseReason,
        bool notificationApiAvailable)
    {
        if (baseReason is not null)
        {
            return new WindowsFeatureAvailability(
                WindowsFeatureIds.Notifications,
                IsSupported: false,
                baseReason,
                MessageForReason(baseReason));
        }

        if (!notificationApiAvailable)
        {
            return new WindowsFeatureAvailability(
                WindowsFeatureIds.Notifications,
                IsSupported: false,
                WindowsAdapterErrorCodes.ApiUnavailable,
                "The Windows notification API is not available on this host.");
        }

        return new WindowsFeatureAvailability(
            WindowsFeatureIds.Notifications,
            IsSupported: true,
            null,
            "The notification API is available on this Windows host.");
    }

    private static string MessageForReason(string reasonCode) => reasonCode switch
    {
        WindowsAdapterErrorCodes.UnsupportedOsVersion => "The Windows build is below the supported compatibility floor.",
        WindowsAdapterErrorCodes.UnsupportedArchitecture => "The process architecture is not supported by this Windows integration feature.",
        WindowsAdapterErrorCodes.UnsupportedPlatform => "The feature is only available on Windows.",
        _ => "The feature is not available on this host."
    };
}
