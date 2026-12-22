using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NOVA.Contracts.Language;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Assistant language interpretation and dialogue surface. It sends text through
/// the application language service, renders structured outcomes, prompts,
/// validation feedback, slots and any declarative plan proposal, and supports
/// abandoning a pending clarification, explicit corrections and session reset.
/// It never executes an operation.
/// </summary>
public sealed partial class AssistantPage : Page
{
    private bool _hasPendingQuestion;
    private bool _busy;
    private string? _currentSessionId;

    /// <summary>Initializes the assistant interpretation page.</summary>
    public AssistantPage()
    {
        InitializeComponent();
        SessionStatusText.Text = BuildIdleStatusText();
        UpdateAbandonButton();
    }

    private async void OnInterpretClick(object sender, RoutedEventArgs e)
    {
        await RunInterpretationAsync(isCorrection: false);
    }

    private async void OnCorrectClick(object sender, RoutedEventArgs e)
    {
        await RunInterpretationAsync(isCorrection: true);
    }

    private async Task RunInterpretationAsync(bool isCorrection)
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
            var result = isCorrection
                ? await AppServices.Language.InterpretCorrectionAsync(input)
                : await AppServices.Language.InterpretAsync(input);
            RenderResult(result);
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

    private async void OnAbandonClick(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var result = await AppServices.Language.AbandonPendingAsync();
            if (result.SessionReset)
            {
                _currentSessionId = null;
            }

            if (result.SessionReset || result.SessionExpired)
            {
                _hasPendingQuestion = false;
            }

            if (result.Status == LanguageSessionActionStatus.Abandoned)
            {
                _hasPendingQuestion = false;
                PromptHeaderText.Text = "Clarification abandoned";
                PromptText.Text = "No pending clarification. Enter a new request or reset the session.";
                PromptOptionsText.Text = string.Empty;
                PromptOptionsText.Visibility = Visibility.Collapsed;
                SessionStatusText.Text = BuildActiveStatusText();
                ShowMessage(
                    "Clarification abandoned",
                    result.Message ?? "The pending clarification was abandoned.",
                    InfoBarSeverity.Informational);
            }
            else if (result.Success)
            {
                _hasPendingQuestion = false;
                if (result.SessionExpired)
                {
                    SessionStatusText.Text = "The previous conversation context expired. " + BuildIdleStatusText();
                }

                ShowMessage(
                    "Nothing to abandon",
                    result.Message ?? "There is no pending clarification to abandon.",
                    InfoBarSeverity.Informational);
            }
            else
            {
                if (result.SessionReset)
                {
                    SessionStatusText.Text = "The previous conversation session was reset. " + BuildIdleStatusText();
                }

                ShowMessage(
                    "Abandon failed",
                    result.Message ?? "The pending clarification could not be abandoned.",
                    InfoBarSeverity.Warning);
            }
        }
        catch (Exception)
        {
            ShowMessage("Abandon failed", "The clarification could not be abandoned. No action was taken.", InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            await AppServices.Language.ResetSessionAsync();
            _hasPendingQuestion = false;
            _currentSessionId = null;
            ResultCard.Visibility = Visibility.Collapsed;
            SessionStatusText.Text = BuildIdleStatusText();
            ShowMessage(
                "Session reset",
                "The next interpretation starts a fresh conversation session.",
                InfoBarSeverity.Informational);
        }
        catch (Exception)
        {
            ShowMessage("Reset failed", "The conversation session could not be reset.", InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void RenderResult(LanguageInteractionResult result)
    {
        if (result.Success && result.Envelope is not null)
        {
            RenderEnvelope(result.Envelope);
            var message = result.Envelope.Outcome == LanguageOutcome.ReadyForPlanning
                ? "A declarative proposal was produced. It is not an action and nothing was executed."
                : "The request was interpreted without proposing an operation.";
            if (result.IsCorrection)
            {
                message = "Correction applied to the conversation context. " + message;
            }

            if (result.SessionExpired)
            {
                message = "The previous conversation context expired after inactivity and a new session started. " + message;
            }

            ShowMessage(
                result.IsCorrection ? "Correction interpreted" : "Interpretation complete",
                message,
                InfoBarSeverity.Success);
            return;
        }

        if (result.SessionReset || result.SessionExpired)
        {
            _hasPendingQuestion = false;
            _currentSessionId = null;
            SessionStatusText.Text = result.SessionReset
                ? "The previous conversation session was reset. " + BuildIdleStatusText()
                : "The previous conversation context expired. " + BuildIdleStatusText();
        }

        var failureMessage = result.Message ?? "The request could not be interpreted.";
        if (result.SessionExpired)
        {
            failureMessage = "The previous context expired after inactivity. " + failureMessage;
        }

        ShowMessage("Interpretation failed", failureMessage, InfoBarSeverity.Warning);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        InterpretButton.IsEnabled = !busy;
        CorrectButton.IsEnabled = !busy;
        ResetButton.IsEnabled = !busy;
        InputBox.IsEnabled = !busy;
        UpdateAbandonButton();
    }

    private void UpdateAbandonButton()
    {
        AbandonButton.IsEnabled = !_busy && _hasPendingQuestion;
    }

    private void RenderEnvelope(InterpretationEnvelope envelope)
    {
        _currentSessionId = envelope.SessionId;
        _hasPendingQuestion = envelope.Outcome is LanguageOutcome.NeedsClarification or LanguageOutcome.NeedsDisambiguation;
        UpdateAbandonButton();

        OutcomeText.Text = $"Outcome: {envelope.Outcome}  \u2022  Move: {envelope.Move}";
        IntentText.Text = string.IsNullOrWhiteSpace(envelope.IntentId)
            ? "Intent: none resolved"
            : $"Intent: {envelope.IntentName} ({envelope.IntentId})";
        ConfidenceText.Text = $"Confidence: {envelope.Confidence.Level} ({envelope.Confidence.Score:0.00})";

        RenderPrompt(envelope);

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
                    var value = slot.IsValid
                        ? slot.Normalized ?? slot.Raw
                        : $"{slot.Raw} (invalid: {slot.Error ?? "validation failed"})";
                    return $"{slot.Name} ({slot.TypeName}) = {value}";
                });
            SlotsText.Text = $"Slots: {string.Join("; ", slots)}";
        }

        ProposalText.Text = BuildProposalText(envelope);
        ExplanationText.Text = $"Explanation: {envelope.Explanation}";
        SessionIdText.Text =
            $"Session: {envelope.SessionId}  \u2022  Correlation: {envelope.CorrelationId}  \u2022  Schema: v{envelope.SchemaVersion}";

        SessionStatusText.Text = _hasPendingQuestion
            ? $"Session {envelope.SessionId} is awaiting your answer. Reply in the same box, apply a correction, or abandon the clarification. Context expires after {FormatIdleTimeout()} idle."
            : BuildActiveStatusText();
        ResultCard.Visibility = Visibility.Visible;
    }

    private void RenderPrompt(InterpretationEnvelope envelope)
    {
        PromptHeaderText.Text = envelope.Outcome switch
        {
            LanguageOutcome.NeedsClarification => "Clarification needed",
            LanguageOutcome.NeedsDisambiguation => "Choose an option",
            LanguageOutcome.Rejected => "Request rejected",
            LanguageOutcome.ReadyForPlanning => "Ready for planning (proposal only)",
            LanguageOutcome.Recognized => "Recognized, not an action",
            _ => "No matching intent"
        };

        if (envelope.Prompt is null)
        {
            PromptText.Text = envelope.Move == DialogueMove.Rejected
                ? "No action will be taken."
                : "Prompt: none";
            PromptOptionsText.Text = string.Empty;
            PromptOptionsText.Visibility = Visibility.Collapsed;
            return;
        }

        if (envelope.Move == DialogueMove.AskForSlot)
        {
            var slotName = string.IsNullOrWhiteSpace(envelope.Prompt.SlotName)
                ? "value"
                : envelope.Prompt.SlotName;
            var promptText = $"Question ({slotName}): {envelope.Prompt.Text}";
            if (!string.IsNullOrWhiteSpace(envelope.Prompt.SlotName)
                && envelope.Slots.TryGetValue(envelope.Prompt.SlotName, out var slotSnapshot)
                && !slotSnapshot.IsValid)
            {
                var error = string.IsNullOrWhiteSpace(slotSnapshot.Error)
                    ? "The supplied value was not valid."
                    : slotSnapshot.Error;
                promptText += $" Validation: {error}";
            }

            PromptText.Text = promptText;
            PromptOptionsText.Text = string.Empty;
            PromptOptionsText.Visibility = Visibility.Collapsed;
        }
        else if (envelope.Move == DialogueMove.Disambiguate && envelope.Prompt.Options.Count > 0)
        {
            PromptText.Text = envelope.Prompt.Text;
            var options = string.Join(", ", envelope.Prompt.Options.Select(option => option.Name));
            PromptOptionsText.Text = $"Options: {options}. Reply with a phrase that clearly matches one option.";
            PromptOptionsText.Visibility = Visibility.Visible;
        }
        else
        {
            PromptText.Text = envelope.Prompt.Text;
            PromptOptionsText.Text = string.Empty;
            PromptOptionsText.Visibility = Visibility.Collapsed;
        }
    }

    private static string BuildIdleStatusText() =>
        $"No conversation session yet. Context expires after {FormatIdleTimeout()} idle.";

    private string BuildActiveStatusText() =>
        _currentSessionId is null
            ? BuildIdleStatusText()
            : $"Session {_currentSessionId} is active. Enter a new request, correct it, or reset the session. Context expires after {FormatIdleTimeout()} idle.";

    private static string FormatIdleTimeout()
    {
        var timeout = AppServices.Language.SessionIdleTimeout;
        if (timeout.TotalMinutes >= 2)
        {
            return $"{timeout.TotalMinutes:0} minutes";
        }

        if (timeout.TotalMinutes >= 1)
        {
            return "1 minute";
        }

        return $"{Math.Max(1, Math.Round(timeout.TotalSeconds)):0} seconds";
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
