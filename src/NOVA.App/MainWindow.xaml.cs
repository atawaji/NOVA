using Microsoft.UI.Xaml;
using NOVA.Contracts.Settings;
using NOVA.Services;

namespace NOVA;

/// <summary>
/// The application window. This hosts a Frame that displays pages.
/// </summary>
public sealed partial class MainWindow : Window
{
    private bool _shellRebuildPending;
    private bool _subscribed;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        ApplyAppearance(AppServices.Settings.Current);
        AppServices.Settings.Changed += OnSettingsChanged;
        ThemeManager.ShellRebuildRequested += OnShellRebuildRequested;
        Closed += OnClosed;
        _subscribed = true;

        RootFrame.Navigate(typeof(Pages.ShellPage));
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_subscribed)
            {
                ApplyAppearance(e.Settings);
            }
        });
    }

    private void ApplyAppearance(NovaSettings settings)
    {
        RootGrid.RequestedTheme = ThemeManager.ResolveElementTheme(
            settings.AppearanceSettings.InterfaceStyle,
            settings.AppearanceSettings.Theme);
    }

    private void OnShellRebuildRequested(InterfaceStyle style)
    {
        // A whole-application style change rebuilds the shell so every page re-resolves
        // the shared token styles against the newly merged token dictionary. Coalesce
        // quick consecutive changes because the latest tokens are already active.
        if (_shellRebuildPending)
        {
            return;
        }

        _shellRebuildPending = true;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _shellRebuildPending = false;
            RootFrame.BackStack.Clear();
            RootFrame.Navigate(typeof(Pages.ShellPage));
        }))
        {
            _shellRebuildPending = false;
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (_subscribed)
        {
            AppServices.Settings.Changed -= OnSettingsChanged;
            ThemeManager.ShellRebuildRequested -= OnShellRebuildRequested;
            _subscribed = false;
        }

        try
        {
            // Bounded best-effort cleanup of the lazily created PowerShell host.
            AppServices.ShutdownAsync().Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Window closure proceeds even if host cleanup times out or fails.
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Local launch smoke-test hooks (same convention as Spike B).
        var marker = Environment.GetEnvironmentVariable("NOVA_APP_MARKER");
        if (!string.IsNullOrWhiteSpace(marker))
        {
            File.WriteAllText(marker, "window-loaded");
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("NOVA_APP_AUTOCLOSE_MS"), out var delay) && delay > 0)
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(delay);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => Close();
            timer.Start();
        }
    }
}
