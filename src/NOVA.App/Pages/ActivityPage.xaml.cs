using System.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Activity;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// User-visible activity history with status filtering, export preview and
/// redacted diagnostic export. All data comes from the activity service.
/// </summary>
public sealed partial class ActivityPage : Page
{
    /// <summary>Initializes the activity page.</summary>
    public ActivityPage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = RefreshAsync();
    }

    private ActivityStatus? SelectedStatus => StatusFilter.SelectedIndex switch
    {
        1 => ActivityStatus.Succeeded,
        2 => ActivityStatus.Failed,
        3 => ActivityStatus.Info,
        4 => ActivityStatus.Started,
        5 => ActivityStatus.Cancelled,
        6 => ActivityStatus.Denied,
        _ => null
    };

    private async Task RefreshAsync()
    {
        try
        {
            var page = await AppServices.Activity.QueryAsync(new ActivityQuery(
                MaxItems: 200,
                Status: SelectedStatus));

            var summary = page.IsTruncated
                ? $"Showing {page.Items.Count} matching records; {page.TotalCount} retained in total."
                : $"{page.Items.Count} matching record(s); {page.TotalCount} retained in total.";
            if (page.SkippedCorruptEntries > 0)
            {
                summary += $" {page.SkippedCorruptEntries} corrupt stored entries were skipped.";
            }

            SummaryText.Text = summary;
            RenderEvents(page.Items);
        }
        catch (Exception ex)
        {
            ShowMessage("Activity unavailable", $"Unable to load activity: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private void RenderEvents(IReadOnlyList<ActivityEvent> items)
    {
        EventsPanel.Children.Clear();
        if (items.Count == 0)
        {
            EventsPanel.Children.Add(new TextBlock
            {
                Text = "No activity records match the current filter.",
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
            });
            return;
        }

        foreach (var item in items)
        {
            EventsPanel.Children.Add(CreateEventCard(item));
        }
    }

    private static Border CreateEventCard(ActivityEvent item)
    {
        var details = new StackPanel { Spacing = 4 };
        var localTime = item.TimestampUtc.ToLocalTime();
        details.Children.Add(new TextBlock
        {
            Text = $"{localTime:yyyy-MM-dd HH:mm:ss}  •  {item.Status}  •  {item.Action}",
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });

        var summaryParts = new List<string> { $"Category: {item.Category}" };
        if (!string.IsNullOrWhiteSpace(item.TargetSummary))
        {
            summaryParts.Add($"Target: {item.TargetSummary}");
        }

        if (!string.IsNullOrWhiteSpace(item.CapabilityId))
        {
            summaryParts.Add($"Capability: {item.CapabilityId}");
        }

        if (item.DurationMs is not null)
        {
            summaryParts.Add($"Duration: {item.DurationMs} ms");
        }

        if (!string.IsNullOrWhiteSpace(item.Actor))
        {
            summaryParts.Add($"Actor: {item.Actor}");
        }

        details.Children.Add(new TextBlock
        {
            Text = string.Join("  •  ", summaryParts),
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
        });

        if (item.Metadata is { Count: > 0 })
        {
            var metadata = string.Join(
                "; ",
                item.Metadata.Take(5).Select(pair => $"{pair.Key}={pair.Value}"));
            details.Children.Add(new TextBlock
            {
                Text = $"Details: {metadata}",
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
            });
        }

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["NovaCardStyle"],
            Child = details
        };
        AutomationProperties.SetName(
            card,
            $"{item.Action}, status {item.Status}, {localTime:yyyy-MM-dd HH:mm:ss}");
        return card;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private async void OnPreviewExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var preview = await AppServices.Activity.GetExportPreviewAsync();
            var content = new StringBuilder();
            content.AppendLine($"Events to export: {preview.EventCount}");
            if (preview.OldestUtc is not null && preview.NewestUtc is not null)
            {
                content.AppendLine(
                    $"Range: {preview.OldestUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss} to {preview.NewestUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
            }

            content.AppendLine();
            content.AppendLine(preview.RedactionNotice);
            if (preview.Sample.Count > 0)
            {
                content.AppendLine();
                content.AppendLine("Newest sample:");
                foreach (var sample in preview.Sample)
                {
                    content.AppendLine(
                        $"• {sample.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} — {sample.Action} ({sample.Status})");
                }
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Diagnostic export preview",
                Content = new TextBlock
                {
                    Text = content.ToString(),
                    TextWrapping = TextWrapping.Wrap
                },
                CloseButtonText = "Close"
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            ShowMessage("Preview unavailable", $"Unable to build export preview: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var destination = AppServices.CreateDiagnosticExportPath();
            var result = await AppServices.ExportDiagnosticsAsync(destination);
            if (result.Success)
            {
                ShowMessage(
                    "Diagnostic export complete",
                    $"{result.Message} Saved to {result.Path}",
                    InfoBarSeverity.Success);
                await RefreshAsync();
            }
            else
            {
                ShowMessage(
                    "Diagnostic export failed",
                    result.Message ?? "The export could not be written.",
                    InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Diagnostic export failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        ActivityInfoBar.Title = title;
        ActivityInfoBar.Message = message;
        ActivityInfoBar.Severity = severity;
        ActivityInfoBar.IsOpen = true;
    }
}
