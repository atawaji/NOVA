using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsIntegrationContractsTests
{
    [Fact]
    public void Outcome_factories_normalize_codes_and_messages()
    {
        var success = WindowsAdapterOutcome.Success("  completed\u0007  ");
        Assert.Equal(WindowsAdapterStatus.Succeeded, success.Status);
        Assert.True(success.IsSuccess);
        Assert.Null(success.ErrorCode);
        Assert.Equal("completed", success.Message);

        var failure = WindowsAdapterOutcome.Failure("bad code!", "failed\noperation");
        Assert.Equal(WindowsAdapterStatus.Failed, failure.Status);
        Assert.Equal(WindowsAdapterErrorCodes.OsError, failure.ErrorCode);
        Assert.Equal("failed operation", failure.Message);

        var unsupported = WindowsAdapterOutcome.Unsupported(null, " ");
        Assert.Equal(WindowsAdapterStatus.Unsupported, unsupported.Status);
        Assert.Equal(WindowsAdapterErrorCodes.NotSupported, unsupported.ErrorCode);
        Assert.Equal("The operation is not supported on this host.", unsupported.Message);

        var cancelled = WindowsAdapterOutcome.Cancelled();
        Assert.Equal(WindowsAdapterStatus.Cancelled, cancelled.Status);
        Assert.Equal(WindowsAdapterErrorCodes.Cancelled, cancelled.ErrorCode);

        var timedOut = WindowsAdapterOutcome.TimedOut();
        Assert.Equal(WindowsAdapterStatus.TimedOut, timedOut.Status);
        Assert.Equal(WindowsAdapterErrorCodes.TimedOut, timedOut.ErrorCode);

        var uncertain = WindowsAdapterOutcome.Uncertain("unsafe code", "uncertain");
        Assert.Equal(WindowsAdapterStatus.OutcomeUnknown, uncertain.Status);
        Assert.Equal(WindowsAdapterErrorCodes.OutcomeUnknown, uncertain.ErrorCode);
    }

    [Fact]
    public void Outcome_messages_are_bounded()
    {
        var longMessage = new string('x', 1000);
        var outcome = WindowsAdapterOutcome.Success(longMessage);
        Assert.Equal(WindowsIntegrationContract.MaxSafeMessageLength, outcome.Message.Length);
    }

    [Fact]
    public void Report_finds_features_by_exact_identifier()
    {
        var report = new OperatingSystemCapabilityReport
        {
            SchemaVersion = WindowsIntegrationContract.CurrentSchemaVersion,
            IsWindows = true,
            OsVersion = new Version(10, 0, 26300),
            Architecture = NOVA.Contracts.Capabilities.CapabilityArchitecture.X64,
            MeetsMinimumVersion = true,
            Features =
            [
                new WindowsFeatureAvailability(WindowsFeatureIds.SystemInfo, true, null, "available"),
                new WindowsFeatureAvailability(WindowsFeatureIds.Notifications, false, "api_unavailable", "unavailable")
            ]
        };

        Assert.True(report.IsFeatureSupported(WindowsFeatureIds.SystemInfo));
        Assert.False(report.IsFeatureSupported(WindowsFeatureIds.Notifications));
        Assert.False(report.IsFeatureSupported("missing.feature"));
        Assert.NotNull(report.FindFeature(WindowsFeatureIds.Notifications));
        Assert.Null(report.FindFeature("missing.feature"));
    }
}
