using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Navigation;
using NOVA.Contracts.Settings;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Dashboard overview. It reads state only through NOVA application services.
/// </summary>
public sealed partial class DashboardPage : Page
{
    /// <summary>Initializes the dashboard page.</summary>
    public DashboardPage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            var page = await AppServices.Activity.QueryAsync(new ActivityQuery(MaxItems: 1));
            ActivitySummaryText.Text = page.TotalCount == 1
                ? "1 activity record is retained."
                : $"{page.TotalCount} activity records are retained.";
            if (page.SkippedCorruptEntries > 0)
            {
                ActivitySummaryText.Text += $" {page.SkippedCorruptEntries} corrupt stored entries were skipped.";
            }
        }
        catch (Exception)
        {
            ActivitySummaryText.Text = "Activity summary is temporarily unavailable.";
        }

        var load = AppServices.SettingsLoadResult;
        var message = load.Status switch
        {
            SettingsLoadStatus.Loaded => "Settings loaded from your validated configuration.",
            SettingsLoadStatus.RecoveredFromLastGood => "Settings recovered from the last-known-good backup after a problem with the primary file.",
            SettingsLoadStatus.RejectedPrimary => "The primary settings file was rejected; built-in defaults are active.",
            _ => "Built-in default settings are active."
        };
        SettingsStatusText.Text = message;
    }

    private void OnOpenActivityClick(object sender, RoutedEventArgs e) => Navigate(RouteIds.Activity);

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => Navigate(RouteIds.Settings);

    private void OnOpenAssistantClick(object sender, RoutedEventArgs e) => Navigate(RouteIds.Assistant);

    private void Navigate(string routeId)
    {
        var result = AppServices.Navigation.Navigate(routeId);
        if (!result.Success)
        {
            DashboardInfoBar.Title = "Navigation failed";
            DashboardInfoBar.Message = result.Message ?? "The requested route could not be opened.";
            DashboardInfoBar.Severity = InfoBarSeverity.Warning;
            DashboardInfoBar.IsOpen = true;
        }
    }
}
