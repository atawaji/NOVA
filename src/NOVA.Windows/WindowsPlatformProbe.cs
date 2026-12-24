using System.Runtime.InteropServices;
using NOVA.Contracts.Capabilities;

namespace NOVA.Windows;

/// <summary>
/// Internal platform probe used by adapters and OS capability detection. Tests
/// substitute this probe to simulate unsupported operating systems and missing APIs.
/// </summary>
internal interface IWindowsPlatformProbe
{
    bool IsWindows { get; }

    Version OsVersion { get; }

    CapabilityArchitecture Architecture { get; }

    bool IsNotificationApiAvailable { get; }
}

internal sealed class DefaultWindowsPlatformProbe : IWindowsPlatformProbe
{
    private const string ToastNotificationManagerTypeName =
        "Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType=WindowsRuntime";

    public bool IsWindows => OperatingSystem.IsWindows();

    public Version OsVersion => Environment.OSVersion.Version;

    public CapabilityArchitecture Architecture => RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X86 => CapabilityArchitecture.X86,
        System.Runtime.InteropServices.Architecture.X64 => CapabilityArchitecture.X64,
        System.Runtime.InteropServices.Architecture.Arm64 => CapabilityArchitecture.Arm64,
        _ => CapabilityArchitecture.Unknown
    };

    public bool IsNotificationApiAvailable =>
        IsWindows
        && WindowsAdapterRules.MeetsMinimumVersion(OsVersion)
        && Type.GetType(ToastNotificationManagerTypeName) is not null;
}
