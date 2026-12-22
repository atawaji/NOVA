using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NOVA.Contracts.Language;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// F03 language interpretation surface. It sends text through the application
/// language service and renders the structured outcome, prompts, slots and any
/// declarative plan proposal. It never executes an operation.
/// </summary>
public sealed partial class AssistantPage : Page
{
    /// <summary>Initializes the assistant interpretation page.</summary>
    public AssistantPage()
    {
        InitializeComponent();
    }

    private async void OnInterpretClick(object sender, RoutedEventArgs e)
    {
        var input = InputBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            ShowMessage("Enter a request", "Type a request such as \"open notepad\" before interpreting.", InfoBarSeverity.Informational);
            return;
        }

        SetBusy(true);
        try
        {
            var result = await AppServices.Language.InterpretAsync(input);
            if (result.Success && result.Envelope is not null)
            {
                RenderEnvelope(result.Envelope);
                ShowMessage(
                    "Interpretation complete",
                    result.Envelope.Outcome == LanguageOutcome.ReadyForPlanning
                        ? "A declarative proposal was produced. It is not an action and nothing was executed."
                        : "The request was interpreted without proposing an operation.",
                    InfoBarSeverity.Success);
            }
            else
            {
                var message = result.Message ?? "The request could not be interpreted.";
                ShowMessage("Interpretation failed", message, InfoBarSeverity.Warning);
                SessionStatusText.Text = result.SessionReset
                    ? "The previous conversation session was reset. The next request starts a new session."
                    : SessionStatusText.Text;
            }
        }
        catch (Exception)
        {
            ShowMessage(
                "Interpretation failed",
                "The language service is unavailable. No action was taken.",
                InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await AppServices.Language.ResetSessionAsync();
            ResultCard.Visibility = Visibility.Collapsed;
            SessionStatusText.Text = "No conversation session yet.";
            ShowMessage("Session reset", "The next interpretation starts a fresh conversation session.", InfoBarSeverity.Informational);
        }
        catch (Exception)
        {
            ShowMessage("Reset failed", "The conversation session could not be reset.", InfoBarSeverity.Error);
        }
    }

    private void SetBusy(bool busy)
    {
        InterpretButton.IsEnabled = !busy;
        ResetButton.IsEnabled = !busy;
        InputBox.IsEnabled = !busy;
    }

    private void RenderEnvelope(InterpretationEnvelope envelope)
    {
        OutcomeText.Text = $"Outcome: {envelope.Outcome}  \u2022  Move: {envelope.Move}";
        IntentText.Text = string.IsNullOrWhiteSpace(envelope.IntentId)
            ? "Intent: none resolved"
            : $"Intent: {envelope.IntentName} ({envelope.IntentId})";
        ConfidenceText.Text = $"Confidence: {envelope.Confidence.Level} ({envelope.Confidence.Score:0.00})";

        if (envelope.Prompt is null)
        {
            PromptText.Text = "Prompt: none";
            PromptOptionsText.Text = string.Empty;
            PromptOptionsText.Visibility = Visibility.Collapsed;
        }
        else
        {
            PromptText.Text = $"Prompt: {envelope.Prompt.Text}";
            if (envelope.Prompt.Options.Count > 0)
            {
                var options = string.Join(", ", envelope.Prompt.Options.Select(option => option.Name));
                PromptOptionsText.Text = $"Options: {options}. Reply with a phrase that clearly matches one option.";
                PromptOptionsText.Visibility = Visibility.Visible;
            }
            else
            {
                PromptOptionsText.Text = string.Empty;
                PromptOptionsText.Visibility = Visibility.Collapsed;
            }
        }

        if (envelope.Slots.Count == 0)
        {
            SlotsText.Text = "Slots: none collected";
        }
        else
        {
            var slots = envelope.Slots.Values
                .OrderBy(slot => slot.Name, StringComparer.OrdinalIgnoreCase)
                .Select(slot =>
                {
                    var value = slot.IsValid ? slot.Normalized ?? slot.Raw : $"{slot.Raw} (invalid)";
                    return $"{slot.Name} ({slot.TypeName}) = {value}";
                });
            SlotsText.Text = $"Slots: {string.Join("; ", slots)}";
        }

        ProposalText.Text = BuildProposalText(envelope);
        ExplanationText.Text = $"Explanation: {envelope.Explanation}";
        SessionIdText.Text =
            $"Session: {envelope.SessionId}  \u2022  Correlation: {envelope.CorrelationId}  \u2022  Schema: v{envelope.SchemaVersion}";

        SessionStatusText.Text = envelope.Outcome is LanguageOutcome.NeedsClarification or LanguageOutcome.NeedsDisambiguation
            ? $"Session {envelope.SessionId} is awaiting your answer. Reply in the same box to continue."
            : $"Session {envelope.SessionId} is active. Enter another request or reset the session.";
        ResultCard.Visibility = Visibility.Visible;
    }

    private static string BuildProposalText(InterpretationEnvelope envelope)
    {
        if (envelope.ProposedPlan is null)
        {
            return envelope.Outcome == LanguageOutcome.ReadyForPlanning
                ? "Proposed operation: none supplied."
                : "Proposed operation: none. No action will be taken.";
        }

        var plan = envelope.ProposedPlan;
        var lines = new List<string>
        {
            $"Proposed operation (NOT executed): {plan.Steps.Count} step(s), status {plan.Status}, confidence {plan.Confidence:0.00}."
        };

        foreach (var step in plan.Steps)
        {
            var parameters = step.Parameters.Count == 0
                ? "no parameters"
                : string.Join(", ", step.Parameters.Select(pair => $"{pair.Key}={pair.Value}"));
            var claims = new List<string>();
            if (!string.IsNullOrWhiteSpace(step.Permission))
            {
                claims.Add($"claimed permission {step.Permission}");
            }

            if (!string.IsNullOrWhiteSpace(step.Risk))
            {
                claims.Add($"claimed risk {step.Risk}");
            }

            var claimText = claims.Count == 0 ? string.Empty : $" ({string.Join(", ", claims)})";
            lines.Add($"Step: {step.CapabilityId} [{parameters}]{claimText}");
        }

        lines.Add("These claims come from language configuration and are not trusted. Capability registry validation, authorization and exact-plan confirmation are required before anything can run; that pipeline is not available yet.");
        return string.Join(Environment.NewLine, lines);
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        AssistantInfoBar.Title = title;
        AssistantInfoBar.Message = message;
        AssistantInfoBar.Severity = severity;
        AssistantInfoBar.IsOpen = true;
    }
}
