using Microsoft.UI.Xaml.Controls;

namespace NOVA.Services;

/// <summary>A transient shell-level status message raised across a shell rebuild.</summary>
/// <param name="Title">Short InfoBar title.</param>
/// <param name="Message">User-facing explanation.</param>
/// <param name="Severity">InfoBar severity.</param>
internal sealed record ShellNotice(string Title, string Message, InfoBarSeverity Severity);

/// <summary>
/// Holds one pending shell-level notice so a confirmation raised just before a
/// whole-application style rebuild is displayed by the newly created shell instead
/// of being written to the discarded page.
/// </summary>
internal static class ShellNotices
{
    private static ShellNotice? _pending;

    /// <summary>Posts a notice for the next shell load, replacing any older pending notice.</summary>
    /// <param name="title">Short InfoBar title.</param>
    /// <param name="message">User-facing explanation.</param>
    /// <param name="severity">InfoBar severity.</param>
    public static void Post(string title, string message, InfoBarSeverity severity) =>
        _pending = new ShellNotice(title, message, severity);

    /// <summary>Returns and clears the pending notice, if any.</summary>
    /// <returns>The pending notice, or <see langword="null"/> when none was posted.</returns>
    public static ShellNotice? Consume()
    {
        var notice = _pending;
        _pending = null;
        return notice;
    }
}
