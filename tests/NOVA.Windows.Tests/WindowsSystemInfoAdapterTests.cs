using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsSystemInfoAdapterTests
{
    [Fact]
    public async Task Read_returns_bounded_fields_without_architecture_by_default()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            IsWindows = true,
            OsVersion = new Version(10, 0, 26300),
            Architecture = CapabilityArchitecture.X64
        };
        var adapter = new WindowsSystemInfoAdapter(probe);

        var result = await adapter.ReadAsync(new SystemInfoRequest());

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal("10.0.26300", result.OsVersion);
        Assert.Equal("Windows", result.Platform);
        Assert.Null(result.Architecture);
    }

    [Fact]
    public async Task Read_includes_architecture_when_requested()
    {
        var probe = new FakeWindowsPlatformProbe
        {
            Architecture = CapabilityArchitecture.Arm64
        };
        var adapter = new WindowsSystemInfoAdapter(probe);

        var result = await adapter.ReadAsync(new SystemInfoRequest(IncludeArchitecture: true));

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal("arm64", result.Architecture);
    }

    [Theory]
    [InlineData(CapabilityArchitecture.X86, "x86")]
    [InlineData(CapabilityArchitecture.X64, "x64")]
    [InlineData(CapabilityArchitecture.Arm64, "arm64")]
    [InlineData(CapabilityArchitecture.Any, "unknown")]
    [InlineData(CapabilityArchitecture.Unknown, "unknown")]
    public async Task Read_formats_architecture(CapabilityArchitecture architecture, string expected)
    {
        var adapter = new WindowsSystemInfoAdapter(new FakeWindowsPlatformProbe
        {
            Architecture = architecture
        });

        var result = await adapter.ReadAsync(new SystemInfoRequest(IncludeArchitecture: true));

        Assert.Equal(expected, result.Architecture);
    }

    [Fact]
    public async Task Read_formats_missing_version_as_unknown()
    {
        var adapter = new WindowsSystemInfoAdapter(new FakeWindowsPlatformProbe
        {
            OsVersion = null!
        });

        var result = await adapter.ReadAsync(new SystemInfoRequest());

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal("unknown", result.OsVersion);
    }

    [Fact]
    public async Task Cancelled_read_returns_cancelled_outcome()
    {
        var adapter = new WindowsSystemInfoAdapter(new FakeWindowsPlatformProbe());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await adapter.ReadAsync(new SystemInfoRequest(), cancellation.Token);

        Assert.Equal(WindowsAdapterStatus.Cancelled, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.Cancelled, result.Outcome.ErrorCode);
        Assert.Null(result.OsVersion);
    }

    [Fact]
    public async Task Non_windows_host_returns_unsupported()
    {
        var adapter = new WindowsSystemInfoAdapter(new FakeWindowsPlatformProbe
        {
            IsWindows = false
        });

        var result = await adapter.ReadAsync(new SystemInfoRequest());

        Assert.Equal(WindowsAdapterStatus.Unsupported, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, result.Outcome.ErrorCode);
    }

    [Fact]
    public async Task Host_read_is_non_destructive_and_safe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await new WindowsSystemInfoAdapter().ReadAsync(new SystemInfoRequest(true));

        Assert.True(result.Outcome.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.OsVersion));
        Assert.Equal("Windows", result.Platform);
        Assert.Contains(result.Architecture, new[] { "x86", "x64", "arm64", "unknown" });
    }

    [Fact]
    public async Task Null_request_is_rejected()
    {
        var adapter = new WindowsSystemInfoAdapter(new FakeWindowsPlatformProbe());
        await Assert.ThrowsAsync<ArgumentNullException>(() => adapter.ReadAsync(null!));
    }
}
