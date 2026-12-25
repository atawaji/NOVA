using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Settings;
using NOVA.Core.Navigation;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Typed settings editor with validation feedback, last-known-good recovery
/// messaging and reset support. Mandatory security controls are display-only.
/// </summary>
public sealed partial class SettingsPage : Page
{
    /// <summary>Initializes the settings page.</summary>
    public SettingsPage()
    {
        InitializeComponent();
        foreach (var route in RouteRegistry.Routes)
        {
            StartRouteBox.Items.Add(new ComboBoxItem
            {
                Content = route.Title,
                Tag = route.Id
            });
        }
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadControls(AppServices.Settings.Current);
    }

    private void LoadControls(NovaSettings settings)
    {
        var application = settings.ApplicationSettings;
        var startIndex = 0;
        for (var index = 0; index < StartRouteBox.Items.Count; index++)
        {
            if (StartRouteBox.Items[index] is ComboBoxItem item
                && string.Equals(item.Tag as string, application.StartRouteId, StringComparison.Ordinal))
            {
                startIndex = index;
                break;
            }
        }

        StartRouteBox.SelectedIndex = startIndex;
        ThemeBox.SelectedIndex = Math.Clamp((int)settings.AppearanceSettings.Theme, 0, 2);
        InterfaceStyleBox.SelectedIndex = Math.Clamp(
            InterfaceStyles.All.ToList().IndexOf(settings.AppearanceSettings.InterfaceStyle),
            0,
            InterfaceStyles.All.Count - 1);
        ReducedMotionBox.IsChecked = settings.AppearanceSettings.ReducedMotion;
        LanguageBox.Text = settings.LanguageSettings.UiLanguage;
        VerbosityBox.SelectedIndex = Math.Clamp((int)settings.LanguageSettings.Verbosity, 0, 1);
        RetentionBox.Value = settings.PrivacySettings.ActivityRetentionDays;
        MaxEntriesBox.Value = settings.PrivacySettings.MaxActivityEntries;
        IncludeTargetSummariesBox.IsChecked = settings.PrivacySettings.IncludeTargetSummaries;
        DiagnosticLevelBox.SelectedIndex = Math.Clamp((int)settings.DiagnosticsSettings.MinimumLevel, 0, 3);
        DisabledModulesBox.Text = string.Join(", ", settings.ModuleSettings.DisabledModules);
        SecurityPolicyText.Text =
            $"Confirmation required: {(MandatorySecurityPolicy.ConfirmationRequired ? "Yes" : "No")}  •  " +
            $"Elevation allowed: {(MandatorySecurityPolicy.ElevationAllowed ? "Yes" : "No")}  •  " +
            $"Raw shell execution allowed: {(MandatorySecurityPolicy.RawShellExecutionAllowed ? "Yes" : "No")}";
    }

    private NovaSettings BuildFromControls()
    {
        var startRouteId = (StartRouteBox.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
        var disabledModules = (DisabledModulesBox.Text ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new NovaSettings(
            NovaSettings.CurrentSchemaVersion,
            new ApplicationSettings(startRouteId),
            new AppearanceSettings(
                (AppTheme)Math.Clamp(ThemeBox.SelectedIndex, 0, 2),
                ReducedMotionBox.IsChecked == true,
                InterfaceStyles.All[Math.Clamp(InterfaceStyleBox.SelectedIndex, 0, InterfaceStyles.All.Count - 1)]),
            new LanguageSettings(
                LanguageBox.Text ?? string.Empty,
                (AssistantVerbosity)Math.Clamp(VerbosityBox.SelectedIndex, 0, 1)),
            new PrivacySettings(
                ToInteger(RetentionBox.Value),
                ToInteger(MaxEntriesBox.Value),
                IncludeTargetSummariesBox.IsChecked == true),
            new DiagnosticsSettings((DiagnosticLevel)Math.Clamp(DiagnosticLevelBox.SelectedIndex, 0, 3)),
            new ModuleSettings(disabledModules));
    }

    private static int ToInteger(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0;
        }

        return (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await AppServices.SaveSettingsAsync(BuildFromControls());
            if (result.Success)
            {
                var styleChanged = ThemeManager.Apply(result.Settings.AppearanceSettings.InterfaceStyle);
                LoadControls(result.Settings);
                if (styleChanged)
                {
                    ShellNotices.Post(
                        "Settings saved",
                        "Your validated settings are active and will be used on the next launch.",
                        InfoBarSeverity.Success);
                }
                else
                {
                    ShowMessage(
                        "Settings saved",
                        "Your validated settings are active and will be used on the next launch.",
                        InfoBarSeverity.Success);
                }
            }
            else
            {
                var details = string.Join(
                    Environment.NewLine,
                    result.Errors.Select(error => $"{error.Field}: {error.Message}"));
                ShowMessage(
                    "Settings not saved",
                    $"Nothing was changed. Fix these validation problems:{Environment.NewLine}{details}",
                    InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Settings not saved", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        var confirmation = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Restore default settings?",
            Content = "This replaces your saved preferences with built-in defaults. Activity history is not deleted.",
            PrimaryButtonText = "Restore defaults",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var result = await AppServices.ResetSettingsAsync();
            if (result.Success)
            {
                var styleChanged = ThemeManager.Apply(result.Settings.AppearanceSettings.InterfaceStyle);
                LoadControls(result.Settings);
                if (styleChanged)
                {
                    ShellNotices.Post(
                        "Defaults restored",
                        "Built-in default settings are active.",
                        InfoBarSeverity.Success);
                }
                else
                {
                    ShowMessage("Defaults restored", "Built-in default settings are active.", InfoBarSeverity.Success);
                }
            }
            else
            {
                ShowMessage(
                    "Reset failed",
                    string.Join(Environment.NewLine, result.Errors.Select(error => error.Message)),
                    InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Reset failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        SettingsInfoBar.Title = title;
        SettingsInfoBar.Message = message;
        SettingsInfoBar.Severity = severity;
        SettingsInfoBar.IsOpen = true;
    }
}
