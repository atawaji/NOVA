using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using NOVA.Contracts.Windows;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace NOVA.Windows;

/// <summary>Presents one bounded local Windows toast notification.</summary>
internal interface IWindowsToastPresenter
{
    void Show(string title, string body);
}

internal sealed class DefaultWindowsToastPresenter : IWindowsToastPresenter
{
    private const string ApplicationUserModelId = "NOVA.Desktop";

    public void Show(string title, string body)
    {
        var document = new XmlDocument();
        document.LoadXml(WindowsNotificationAdapter.BuildToastXml(title, body));
        var notification = new ToastNotification(document);
        ToastNotificationManager.CreateToastNotifier(ApplicationUserModelId).Show(notification);
    }
}

/// <summary>
/// Bounded local notification adapter. Content is length-limited and XML-escaped,
/// minimal, and never logged or echoed in results. Missing notification APIs are
/// reported as an unsupported outcome instead of throwing.
/// </summary>
public sealed class WindowsNotificationAdapter : INotificationAdapter
{
    private readonly IWindowsPlatformProbe _probe;
    private readonly IWindowsToastPresenter _presenter;

    /// <summary>Creates an adapter over the current process host.</summary>
    public WindowsNotificationAdapter()
        : this(new DefaultWindowsPlatformProbe(), new DefaultWindowsToastPresenter())
    {
    }

    internal WindowsNotificationAdapter(
        IWindowsPlatformProbe probe,
        IWindowsToastPresenter presenter)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(presenter);
        _probe = probe;
        _presenter = presenter;
    }

    /// <inheritdoc />
    public Task<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Cancelled("The notification was cancelled.")
            });
        }

        if (!_probe.IsWindows)
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.UnsupportedPlatform,
                    "Notifications are only available on Windows.")
            });
        }

        if (!WindowsAdapterRules.MeetsMinimumVersion(_probe.OsVersion))
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.UnsupportedOsVersion,
                    "Notifications require a supported Windows build.")
            });
        }

        if (!_probe.IsNotificationApiAvailable)
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Unsupported(
                    WindowsAdapterErrorCodes.ApiUnavailable,
                    "The Windows notification API is not available on this host.")
            });
        }

        var title = WindowsAdapterRules.NormalizeText(
            request.Title,
            1,
            WindowsIntegrationContract.MaxNotificationTitleLength);
        var body = WindowsAdapterRules.NormalizeText(
            request.Body,
            0,
            WindowsIntegrationContract.MaxNotificationBodyLength);
        if (title is null || body is null)
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.InvalidRequest,
                    "The notification content is not valid.")
            });
        }

        try
        {
            _presenter.Show(title, body);
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Success("The notification was accepted."),
                Accepted = true
            });
        }
        catch (Exception exception) when (exception is COMException
            or Win32Exception
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.NotificationFailed,
                    "The notification could not be presented.")
            });
        }
        catch (Exception)
        {
            return Task.FromResult(new NotificationResult
            {
                Outcome = WindowsAdapterOutcome.Failure(
                    WindowsAdapterErrorCodes.OsError,
                    "The notification request failed unexpectedly.")
            });
        }
    }

    /// <summary>Builds toast XML using escaped text nodes.</summary>
    /// <param name="title">Validated title text.</param>
    /// <param name="body">Validated body text.</param>
    /// <returns>Escaped toast notification XML.</returns>
    internal static string BuildToastXml(string title, string body)
    {
        var toast = new XElement(
            "toast",
            new XElement(
                "visual",
                new XElement(
                    "binding",
                    new XAttribute("template", "ToastGeneric"),
                    new XElement("text", title),
                    new XElement("text", body))));
        return toast.ToString(SaveOptions.DisableFormatting);
    }
}
