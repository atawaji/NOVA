using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Core.Navigation;

namespace NOVA.Pages;

/// <summary>
/// Accessible placeholder shown for routes whose dedicated feature workflow
/// arrives in a later phase. It never performs OS or script operations.
/// </summary>
public sealed partial class PlaceholderPage : Page
{
    /// <summary>Initializes the placeholder page.</summary>
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var routeId = e.Parameter as string ?? string.Empty;
        var route = RouteRegistry.Find(routeId);
        TitleText.Text = route?.Title ?? "NOVA";
        DescriptionText.Text = route?.Description ?? "This route is available in the shell.";
        RouteIdText.Text = $"Route ID: {route?.Id ?? routeId}  •  Group: {route?.Group ?? "NOVA"}";
    }
}
