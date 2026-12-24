using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Windows;

namespace NOVA.Windows;

/// <summary>
/// Read-only system information adapter backed by the .NET runtime's operating
/// system and architecture information. It never modifies system state and returns
/// bounded, privacy-safe text fields.
/// </summary>
public sealed class WindowsSystemInfoAdapter : ISystemInfoAdapter
{
    private readonly IWindowsPlatformProbe _probe;

    /// <summary>Creates an adapter over the current process host.</summary>
    public WindowsSystemInfoAdapter()
        : this(new DefaultWindowsPlatformProbe())
    {
    }

    internal WindowsSystemInfoAdapter(IWindowsPlatformProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
    }

    /// <inheritdoc />
    public Task<SystemInfoResult> ReadAsync(
        SystemInfoRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new SystemInfoResult
            {
                Outcome = WindowsAdapterOutcome.Cancelled("System information read was cancelled.")
            });
        }

        if (!_probe.IsWindows)
        {
            return Task.FromResult(new SystemInfoResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.UnsupportedPlatform,
                    "System information is only available on Windows.")
            });
        }

        try
        {
            var version = FormatVersion(_probe.OsVersion);
            var architecture = request.IncludeArchitecture
                ? FormatArchitecture(_probe.Architecture)
                : null;
            return Task.FromResult(new SystemInfoResult
            {
                Outcome = WindowsAdapterOutcome.Success("System information read."),
                OsVersion = version,
                Platform = "Windows",
                Architecture = architecture
            });
        }
        catch (Exception)
        {
            return Task.FromResult(new SystemInfoResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.OsError,
                    "System information could not be read.")
            });
        }
    }

    internal static string FormatVersion(Version? version)
    {
        if (version is null)
        {
            return "unknown";
        }

        return version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : $"{version.Major}.{version.Minor}";
    }

    internal static string FormatArchitecture(CapabilityArchitecture architecture) =>
        architecture switch
        {
            CapabilityArchitecture.X86 => "x86",
            CapabilityArchitecture.X64 => "x64",
            CapabilityArchitecture.Arm64 => "arm64",
            _ => "unknown"
        };
}
