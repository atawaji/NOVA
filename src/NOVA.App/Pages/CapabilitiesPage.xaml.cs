using System.Globalization;
using System.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Capabilities;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Read-only capability browser and registry diagnostics. It shows declarative
/// metadata from the built-in catalog and accepted manifests and never executes
/// or binds a capability implementation.
/// </summary>
public sealed partial class CapabilitiesPage : Page
{
    private const int MaxDisplayedIssues = 50;

    /// <summary>Initializes the capabilities page.</summary>
    public CapabilitiesPage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        RefreshView();

        var snapshot = AppServices.Capabilities.GetSnapshot();
        if (snapshot.Issues.Count > 0)
        {
            ShowMessage(
                "Capability manifest diagnostics",
                $"{snapshot.Issues.Count} validation issue(s) were found. Rejected manifests are not registered.",
                InfoBarSeverity.Warning);
        }
        else
        {
            CapabilitiesInfoBar.IsOpen = false;
        }
    }

    private void RefreshView()
    {
        try
        {
            var snapshot = AppServices.Capabilities.GetSnapshot();
            var filter = FilterBox.Text?.Trim() ?? string.Empty;
            var entries = snapshot.Entries
                .Where(entry => MatchesFilter(entry, filter))
                .ToArray();

            var enabledCompatible = 0;
            var enabledIncompatible = 0;
            var disabled = 0;
            foreach (var entry in snapshot.Entries)
            {
                if (!entry.IsEnabled)
                {
                    disabled++;
                    continue;
                }

                var resolution = AppServices.Capabilities.Resolve(entry.Descriptor.Id, entry.Descriptor.Version);
                if (resolution.IsResolved)
                {
                    enabledCompatible++;
                }
                else if (resolution.Status == CapabilityResolutionStatus.Incompatible)
                {
                    enabledIncompatible++;
                }
            }

            SummaryText.Text =
                $"{snapshot.Entries.Count} registered metadata entries: {enabledCompatible} enabled and compatible, " +
                $"{enabledIncompatible} enabled but incompatible, {disabled} disabled. " +
                $"Manifest folder: {snapshot.ManifestDirectory}";

            Render(snapshot, entries, filter);
        }
        catch (Exception ex)
        {
            ShowMessage(
                "Capabilities unavailable",
                $"Unable to read capability metadata: {ex.Message}",
                InfoBarSeverity.Error);
        }
    }

    private void Render(
        CapabilityRegistrySnapshot snapshot,
        IReadOnlyList<CapabilityRegistration> entries,
        string filter)
    {
        CapabilitiesPanel.Children.Clear();

        if (snapshot.Issues.Count > 0)
        {
            CapabilitiesPanel.Children.Add(CreateIssueCard(snapshot.Issues));
        }

        if (snapshot.Entries.Count == 0)
        {
            CapabilitiesPanel.Children.Add(CreateEmptyState("No capabilities are registered."));
            return;
        }

        if (entries.Count == 0)
        {
            CapabilitiesPanel.Children.Add(CreateEmptyState($"No capabilities match \"{filter}\"."));
            return;
        }

        var hasManifestEntries = snapshot.Entries.Any(entry =>
            !string.Equals(entry.Source, "built-in", StringComparison.Ordinal));
        if (!hasManifestEntries && snapshot.Issues.Count == 0)
        {
            CapabilitiesPanel.Children.Add(CreateEmptyState(
                "No external capability manifests are loaded. Declarative JSON manifests placed in the manifest folder are validated and listed here; they cannot execute code."));
        }

        foreach (var entry in entries)
        {
            CapabilitiesPanel.Children.Add(CreateCapabilityCard(entry));
        }
    }

    private static Border CreateIssueCard(IReadOnlyList<CapabilityManifestIssue> issues)
    {
        var details = new StackPanel { Spacing = 4 };
        details.Children.Add(new TextBlock
        {
            Text = "Manifest diagnostics",
            FontWeight = FontWeights.SemiBold
        });

        var shown = issues.Take(MaxDisplayedIssues).ToArray();
        foreach (var issue in shown)
        {
            var capabilitySuffix = string.IsNullOrWhiteSpace(issue.CapabilityId)
                ? string.Empty
                : $" [{issue.CapabilityId}]";
            details.Children.Add(new TextBlock
            {
                Text = $"{issue.Severity}: {issue.Code} ({issue.Source}){capabilitySuffix} — {issue.Message}",
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
            });
        }

        if (issues.Count > shown.Length)
        {
            details.Children.Add(new TextBlock
            {
                Text = $"...and {issues.Count - shown.Length} more issue(s).",
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
            });
        }

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["NovaCardStyle"],
            Child = details
        };
        AutomationProperties.SetName(card, $"Manifest diagnostics, {issues.Count} issue or issues");
        return card;
    }

    private static TextBlock CreateEmptyState(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
    };

    private static Border CreateCapabilityCard(CapabilityRegistration registration)
    {
        var descriptor = registration.Descriptor;
        var resolution = AppServices.Capabilities.Resolve(descriptor.Id, descriptor.Version);
        var status = FormatStatus(resolution);
        var details = new StackPanel { Spacing = 4 };

        details.Children.Add(new TextBlock
        {
            Text = descriptor.DisplayName,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        details.Children.Add(new TextBlock
        {
            Text = $"{descriptor.Id}  •  v{descriptor.Version}  •  {descriptor.Category}  •  {status}",
            TextWrapping = TextWrapping.Wrap
        });
        AddDetail(details, descriptor.Description);
        AddDetail(
            details,
            $"Risk: {FormatRisk(descriptor.Risk)}  •  Confirmation: {(descriptor.RequiresConfirmation ? "required" : "not required")}  •  " +
            $"Idempotent: {(descriptor.IsIdempotent ? "yes" : "no")}  •  " +
            $"Cancellation: {(descriptor.SupportsCancellation ? "supported" : "not supported")}  •  " +
            $"Timeout: {descriptor.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)} s");
        AddDetail(details, $"Permissions: {string.Join(", ", descriptor.RequiredPermissions)}");
        AddDetail(
            details,
            $"Implementation: {descriptor.ImplementationKind} ({descriptor.ImplementationReference}) — metadata only; this page never invokes implementations.");
        AddDetail(details, $"Compatibility: {FormatCompatibility(descriptor.Compatibility)}");
        AddDetail(
            details,
            $"Dependencies: {(descriptor.Dependencies.Count == 0 ? "none" : string.Join(", ", descriptor.Dependencies))}");
        AddDetail(details, $"Verification: {descriptor.VerificationStrategy}");
        AddDetail(details, $"Inputs: {FormatInputs(descriptor.Inputs)}");
        AddDetail(details, $"Outputs: {FormatOutputs(descriptor.Outputs)}");
        AddDetail(details, $"Source: {registration.Source}");

        if (!resolution.IsResolved)
        {
            AddDetail(
                details,
                resolution.Status == CapabilityResolutionStatus.Incompatible
                    ? $"Resolution: unavailable — {resolution.Message}"
                    : $"Resolution: {resolution.Message}");
        }

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["NovaCardStyle"],
            Child = details
        };
        AutomationProperties.SetName(
            card,
            $"{descriptor.DisplayName}, {descriptor.Id} version {descriptor.Version}, {status}");
        return card;
    }

    private static void AddDetail(StackPanel details, string text)
    {
        details.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
        });
    }

    private static string FormatStatus(CapabilityResolutionResult resolution) => resolution.Status switch
    {
        CapabilityResolutionStatus.Resolved => "Enabled and compatible",
        CapabilityResolutionStatus.Disabled => "Disabled",
        CapabilityResolutionStatus.Incompatible => "Incompatible on this device",
        CapabilityResolutionStatus.VersionMismatch => "Version mismatch",
        _ => "Unavailable"
    };

    private static string FormatRisk(CapabilityRiskLevel risk) => risk switch
    {
        CapabilityRiskLevel.ReadOnly => "Read-only",
        CapabilityRiskLevel.LowImpactWrite => "Low-impact write",
        CapabilityRiskLevel.HighImpact => "High-impact",
        _ => risk.ToString()
    };

    private static string FormatCompatibility(CapabilityCompatibilityRequirement compatibility)
    {
        var builder = new StringBuilder();
        builder.Append(compatibility.Platform == CapabilityPlatform.Any
            ? "Any platform"
            : compatibility.Platform.ToString());
        if (compatibility.MinimumPlatformVersion is not null)
        {
            builder.Append(' ').Append(compatibility.MinimumPlatformVersion).Append('+');
        }

        if (compatibility.Architecture != CapabilityArchitecture.Any)
        {
            builder.Append(' ').Append(compatibility.Architecture);
        }

        return builder.ToString();
    }

    private static string FormatInputs(IReadOnlyList<CapabilityParameterDescriptor> inputs)
    {
        if (inputs.Count == 0)
        {
            return "none";
        }

        return string.Join(
            "; ",
            inputs.Select(input =>
            {
                var bounds = input.Type switch
                {
                    CapabilityParameterType.String =>
                        $"{input.MinimumLength ?? 0}-{input.MaximumLength?.ToString(CultureInfo.InvariantCulture)} characters",
                    CapabilityParameterType.Integer =>
                        $"{input.Minimum?.ToString(CultureInfo.InvariantCulture)}-{input.Maximum?.ToString(CultureInfo.InvariantCulture)}",
                    _ => "boolean"
                };
                var required = input.Required ? "required" : "optional";
                var description = string.IsNullOrWhiteSpace(input.Description) ? string.Empty : $": {input.Description}";
                return $"{input.Name} ({input.Type}, {required}, {bounds}){description}";
            }));
    }

    private static string FormatOutputs(IReadOnlyList<CapabilityOutputFieldDescriptor> outputs)
    {
        if (outputs.Count == 0)
        {
            return "none";
        }

        return string.Join(
            "; ",
            outputs.Select(output =>
            {
                var description = string.IsNullOrWhiteSpace(output.Description) ? string.Empty : $": {output.Description}";
                return $"{output.Name} ({output.Type}){description}";
            }));
    }

    private static bool MatchesFilter(CapabilityRegistration registration, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        var descriptor = registration.Descriptor;
        return Contains(descriptor.Id, filter)
            || Contains(descriptor.DisplayName, filter)
            || Contains(descriptor.Description, filter)
            || Contains(descriptor.Category, filter)
            || Contains(FormatRisk(descriptor.Risk), filter)
            || Contains(descriptor.ImplementationReference, filter)
            || Contains(registration.Source, filter)
            || descriptor.RequiredPermissions.Any(permission => Contains(permission, filter))
            || descriptor.Dependencies.Any(dependency => Contains(dependency, filter));
    }

    private static bool Contains(string? value, string filter) =>
        !string.IsNullOrEmpty(value) && value.Contains(filter, StringComparison.OrdinalIgnoreCase);

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (FilterBox is null || CapabilitiesPanel is null)
        {
            return;
        }

        RefreshView();
    }

    private async void OnReloadClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await AppServices.ReloadCapabilitiesAsync();
            RefreshView();
            if (result.Success)
            {
                ShowMessage("Capability manifests reloaded", result.Message, InfoBarSeverity.Success);
            }
            else
            {
                ShowMessage(
                    "Capability manifests need attention",
                    result.Message,
                    InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            RefreshView();
            ShowMessage(
                "Manifest reload failed",
                $"Unable to reload capability manifests: {ex.Message}",
                InfoBarSeverity.Error);
        }
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        CapabilitiesInfoBar.Title = title;
        CapabilitiesInfoBar.Message = message;
        CapabilitiesInfoBar.Severity = severity;
        CapabilitiesInfoBar.IsOpen = true;
    }
}
