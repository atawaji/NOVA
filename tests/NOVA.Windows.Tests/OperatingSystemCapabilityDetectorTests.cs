using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class OperatingSystemCapabilityDetectorTests
{
    [Fact]
    public void Supported_windows_host_reports_all_features()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = true,
            OsVersion = new Version(10, 0, 26300),
            Architecture = CapabilityArchitecture.X64,
            IsNotificationApiAvailable = true
        };
        var report = new OperatingSystemCapabilityDetector(probe).Detect();

        Assert.Equal(WindowsIntegrationContract.CurrentSchemaVersion, report.SchemaVersion);
        Assert.True(report.IsWindows);
        Assert.Equal(new Version(10, 0, 26300), report.OsVersion);
        Assert.Equal(CapabilityArchitecture.X64, report.Architecture);
        Assert.True(report.MeetsMinimumVersion);
        Assert.Null(report.ReasonCode);
        Assert.Equal(
            [
                WindowsFeatureIds.SystemInfo,
                WindowsFeatureIds.ApplicationLaunch,
                WindowsFeatureIds.ShellIntegration,
                WindowsFeatureIds.Notifications
            ],
            report.Features.Select(feature => feature.FeatureId).ToArray());
        Assert.All(report.Features, feature =>
        {
            Assert.True(feature.IsSupported);
            Assert.Null(feature.ReasonCode);
            Assert.NotEmpty(feature.Message);
        });
    }

    [Fact]
    public void Minimum_supported_build_is_supported()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = true,
            OsVersion = new Version(10, 0, WindowsIntegrationContract.MinimumSupportedBuild),
            Architecture = CapabilityArchitecture.X64
        };
        var report = new OperatingSystemCapabilityDetector(probe).Detect();

        Assert.True(report.MeetsMinimumVersion);
        Assert.Null(report.ReasonCode);
        Assert.True(report.IsFeatureSupported(WindowsFeatureIds.SystemInfo));
        Assert.True(report.IsFeatureSupported(WindowsFeatureIds.Notifications));
    }

    [Fact]
    public void Non_windows_host_reports_unsupported_platform()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = false,
            IsNotificationApiAvailable = true
        };
        var report = new OperatingSystemCapabilityDetector(probe).Detect();

        Assert.False(report.IsWindows);
        Assert.False(report.MeetsMinimumVersion);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, report.ReasonCode);
        Assert.All(report.Features, feature =>
        {
            Assert.False(feature.IsSupported);
            Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, feature.ReasonCode);
            Assert.Contains("only available on Windows", feature.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Old_windows_build_reports_unsupported_version()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = true,
            OsVersion = new Version(10, 0, WindowsIntegrationContract.MinimumSupportedBuild - 1),
            Architecture = CapabilityArchitecture.X64
        };
        var report = new OperatingSystemCapabilityDetector(probe).Detect();

        Assert.False(report.MeetsMinimumVersion);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedOsVersion, report.ReasonCode);
        Assert.All(report.Features, feature =>
        {
            Assert.False(feature.IsSupported);
            Assert.Equal(WindowsAdapterErrorCodes.UnsupportedOsVersion, feature.ReasonCode);
            Assert.Contains("supported compatibility floor", feature.Message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("X86")]
    [InlineData("Arm64")]
    [InlineData("Unknown")]
    public void Unsupported_architecture_reports_reason(string architectureName)
    {
        var architecture = architectureName switch
        {
            "X86" => CapabilityArchitecture.X86,
            "Arm64" => CapabilityArchitecture.Arm64,
            _ => CapabilityArchitecture.Unknown
        };
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = true,
            OsVersion = new Version(10, 0, 26300),
            Architecture = architecture
        };
        var report = new OperatingSystemCapabilityDetector(probe).Detect();

        Assert.True(report.MeetsMinimumVersion);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedArchitecture, report.ReasonCode);
        Assert.All(report.Features, feature =>
        {
            Assert.False(feature.IsSupported);
            Assert.Equal(WindowsAdapterErrorCodes.UnsupportedArchitecture, feature.ReasonCode);
        });
    }

    [Fact]
    public void Missing_notification_api_marks_only_notifications_unsupported()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = true,
            OsVersion = new Version(10, 0, 26300),
            Architecture = CapabilityArchitecture.X64,
            IsNotificationApiAvailable = false
        };
        var report = new OperatingSystemCapabilityDetector(probe).Detect();

        Assert.Null(report.ReasonCode);
        Assert.True(report.IsFeatureSupported(WindowsFeatureIds.SystemInfo));
        Assert.True(report.IsFeatureSupported(WindowsFeatureIds.ApplicationLaunch));
        Assert.True(report.IsFeatureSupported(WindowsFeatureIds.ShellIntegration));
        Assert.False(report.IsFeatureSupported(WindowsFeatureIds.Notifications));
        var notification = Assert.IsType<WindowsFeatureAvailability>(
            report.FindFeature(WindowsFeatureIds.Notifications));
        Assert.Equal(WindowsAdapterErrorCodes.ApiUnavailable, notification.ReasonCode);
    }

    [Fact]
    public void Current_host_detection_is_versioned_and_bounded()
    {
        var report = new OperatingSystemCapabilityDetector().Detect();

        Assert.Equal(WindowsIntegrationContract.CurrentSchemaVersion, report.SchemaVersion);
        Assert.NotNull(report.OsVersion);
        Assert.NotEmpty(report.Features);
        Assert.Equal(4, report.Features.Count);
        if (OperatingSystem.IsWindows())
        {
            Assert.True(report.IsWindows);
        }
    }
}
