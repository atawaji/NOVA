using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Settings;
using NOVA.Core.Navigation;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Whole-application interface style picker. Selecting a style validates and saves
/// the choice first, then merges a fresh token dictionary so every route re-resolves
/// the shared tokens after the shell rebuild. Purely visual: no route, capability or
/// execution behavior changes.
/// </summary>
public sealed partial class ExperimentalPage : Page
{
    private InterfaceStyle _activeStyle = InterfaceStyle.Fluent;
    private bool _loadingControls;
    private bool _saving;

    /// <summary>Initializes the experimental page.</summary>
    public ExperimentalPage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var routeId = e.Parameter as string ?? string.Empty;
        var route = RouteRegistry.Find(routeId);
        TitleText.Text = route?.Title ?? "Experimental";
        LoadControls(AppServices.Settings.Current.AppearanceSettings.InterfaceStyle);
    }

    private void LoadControls(InterfaceStyle active)
    {
        _activeStyle = active;
        _loadingControls = true;
        try
        {
            FluentRadio.IsChecked = active == InterfaceStyle.Fluent;
            NeumorphismRadio.IsChecked = active == InterfaceStyle.Neumorphism;
            GlassRadio.IsChecked = active == InterfaceStyle.Glassmorphism;
            CyberRadio.IsChecked = active == InterfaceStyle.Cyber;
            MinimalRadio.IsChecked = active == InterfaceStyle.MinimalModern;
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private async void OnStyleChecked(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        var style = InterfaceStyle.Fluent;
        if (ReferenceEquals(sender, NeumorphismRadio))
        {
            style = InterfaceStyle.Neumorphism;
        }
        else if (ReferenceEquals(sender, GlassRadio))
        {
            style = InterfaceStyle.Glassmorphism;
        }
        else if (ReferenceEquals(sender, CyberRadio))
        {
            style = InterfaceStyle.Cyber;
        }
        else if (ReferenceEquals(sender, MinimalRadio))
        {
            style = InterfaceStyle.MinimalModern;
        }

        if (style == _activeStyle)
        {
            return;
        }

        if (_saving)
        {
            LoadControls(_activeStyle);
            return;
        }

        _saving = true;
        try
        {
            var result = await AppServices.SaveSettingsAsync(
                AppServices.Settings.Current with
                {
                    Appearance = AppServices.Settings.Current.AppearanceSettings with { InterfaceStyle = style }
                });
            if (!result.Success)
            {
                LoadControls(_activeStyle);
                var details = string.Join(
                    Environment.NewLine,
                    result.Errors.Select(error => $"{error.Field}: {error.Message}"));
                ShowMessage(
                    "Style not saved",
                    $"Nothing was changed. Fix these validation problems:{Environment.NewLine}{details}",
                    InfoBarSeverity.Error);
                return;
            }

            _activeStyle = style;
            if (ThemeManager.Apply(style))
            {
                ShellNotices.Post(
                    "Style applied",
                    $"The {DisplayName(style)} interface style is active across the app and saved in settings.",
                    InfoBarSeverity.Success);
            }
            else
            {
                LoadControls(style);
                ShowMessage(
                    "Style applied",
                    $"The {DisplayName(style)} interface style is active across the app and saved in settings.",
                    InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            LoadControls(_activeStyle);
            ShowMessage("Style not saved", $"Nothing was changed. {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            _saving = false;
        }
    }

    private void OnPreviewButtonClick(object sender, RoutedEventArgs e)
    {
        ShowMessage(
            $"{DisplayName(_activeStyle)} preview",
            "The cards, shell background and text styles on this page and every other route share the active style tokens. Platform controls keep their Fluent defaults using the matching contrast palette.",
            InfoBarSeverity.Informational);
    }

    private static string DisplayName(InterfaceStyle style) => style switch
    {
        InterfaceStyle.Neumorphism => "Neumorphism",
        InterfaceStyle.Glassmorphism => "Glassmorphism",
        InterfaceStyle.Cyber => "Cyber futuristic",
        InterfaceStyle.MinimalModern => "Minimal modern",
        _ => "Fluent (production)"
    };

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        ExpInfoBar.Title = title;
        ExpInfoBar.Message = message;
        ExpInfoBar.Severity = severity;
        ExpInfoBar.IsOpen = true;
    }
}
