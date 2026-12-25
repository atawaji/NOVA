using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NOVA.Contracts.Navigation;
using NOVA.Contracts.Settings;
using NOVA.Core.Navigation;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Desktop shell hosting the route navigation pane, back history and content frame.
/// All navigation decisions are delegated to the core navigation service.
/// </summary>
public sealed partial class ShellPage : Page
{
    private readonly Dictionary<string, NavigationViewItem> _routeItems = new(StringComparer.Ordinal);
    private bool _suppressSelection;
    private bool _settingsSubscribed;

    /// <summary>Initializes the shell page.</summary>
    public ShellPage()
    {
        InitializeComponent();
        BuildNavigation();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void BuildNavigation()
    {
        foreach (var group in RouteRegistry.Groups)
        {
            NavView.MenuItems.Add(new NavigationViewItemHeader { Content = group });
            foreach (var route in RouteRegistry.GetRoutesInGroup(group))
            {
                var item = new NavigationViewItem
                {
                    Content = route.Title,
                    Tag = route.Id,
                    Icon = new FontIcon { Glyph = route.IconGlyph },
                    IsEnabled = route.IsEnabled
                };
                AutomationProperties.SetName(item, $"{route.Title} ({route.Group})");
                ToolTipService.SetToolTip(item, route.Description);
                NavView.MenuItems.Add(item);
                _routeItems[route.Id] = item;
            }
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_settingsSubscribed)
        {
            AppServices.Settings.Changed += OnSettingsChanged;
            AppServices.Navigation.NavigationChanged += OnNavigationChanged;
            _settingsSubscribed = true;
        }

        ApplyTheme(AppServices.Settings.Current);

        var route = AppServices.Navigation.CurrentRoute ?? RouteRegistry.Find(RouteIds.Dashboard);
        if (route is not null)
        {
            ApplyRoute(route);
        }

        var notice = ShellNotices.Consume();
        if (notice is not null)
        {
            ShowMessage(notice.Title, notice.Message, notice.Severity);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_settingsSubscribed)
        {
            AppServices.Settings.Changed -= OnSettingsChanged;
            AppServices.Navigation.NavigationChanged -= OnNavigationChanged;
            _settingsSubscribed = false;
        }
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressSelection || args.SelectedItem is not NavigationViewItem item || item.Tag is not string routeId)
        {
            return;
        }

        var result = AppServices.Navigation.Navigate(routeId);
        if (!result.Success)
        {
            ShowMessage("Navigation failed", result.Message ?? "The requested route could not be opened.", InfoBarSeverity.Warning);
            SyncSelection();
        }
    }

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
    {
        var result = AppServices.Navigation.GoBack();
        if (!result.Success)
        {
            ShowMessage("Nothing to go back to", result.Message ?? "There is no previous route.", InfoBarSeverity.Informational);
        }
    }

    private void OnNavigationChanged(object? sender, NavigationChangedEventArgs e)
    {
        ApplyRoute(e.Route);
        _ = RecordNavigationSafeAsync(e.Route.Id);
    }

    private async Task RecordNavigationSafeAsync(string routeId)
    {
        try
        {
            await AppServices.RecordNavigationAsync(routeId);
        }
        catch (Exception)
        {
            // Activity recording must never block navigation or crash the shell.
        }
    }

    private void ApplyRoute(RouteDefinition route)
    {
        SyncSelection(route.Id);
        NavView.Header = route.Title;
        NavView.IsBackEnabled = AppServices.Navigation.CanGoBack;

        var pageType = RoutePageMap.GetPageType(route.Id);
        if (!ContentFrame.Navigate(pageType, route.Id))
        {
            ShowMessage("Page unavailable", $"The page for '{route.Title}' could not be opened.", InfoBarSeverity.Warning);
        }
    }

    private void SyncSelection(string? routeId = null)
    {
        var targetId = routeId ?? AppServices.Navigation.CurrentRoute?.Id;
        _suppressSelection = true;
        try
        {
            if (targetId is not null && _routeItems.TryGetValue(targetId, out var item))
            {
                NavView.SelectedItem = item;
            }
            else
            {
                NavView.SelectedItem = null;
            }
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() => ApplyTheme(e.Settings));
    }

    private void ApplyTheme(NovaSettings settings)
    {
        RequestedTheme = ThemeManager.ResolveElementTheme(
            settings.AppearanceSettings.InterfaceStyle,
            settings.AppearanceSettings.Theme);
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        ShellInfoBar.Title = title;
        ShellInfoBar.Message = message;
        ShellInfoBar.Severity = severity;
        ShellInfoBar.IsOpen = true;
    }
}
