using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Conversation;
using NOVA.Contracts.Language;
using NOVA.Contracts.Learning;
using NOVA.Core.Conversation;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Text-first Assistant conversation surface. It calls only NOVA application
/// services, renders session-scoped history with clearly separated assistant
/// text replies and structured proposed-operation cards, exposes an input
/// composer, progress status and cancellation, and supports explicit abandon,
/// correction and session reset. Proposed operations are never executed here.
/// </summary>
public sealed partial class AssistantPage : Page
{
    private ConversationSnapshot _snapshot = new(
        null,
        Array.Empty<ConversationEntry>(),
        false,
        ConversationService.DefaultMaxEntries);
    private bool _busy;
    private bool _learningBusy;
    private bool _learningLoadNoticeShown;
    private CancellationTokenSource? _requestCts;
    private string? _lastCorrectionInput;
    private string? _lastCorrectionIntentId;
    private readonly List<(Button Button, bool EnabledWhenIdle)> _reviewButtons = [];

    /// <summary>Initializes the assistant conversation page.</summary>
    public AssistantPage()
    {
        InitializeComponent();
        PopulateIntentChoices();
        RenderLearning(AppServices.Vocabulary.GetSnapshot());
        RenderSnapshot(AppServices.Conversation.GetSnapshot());
    }

    /// <inheritdoc />
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        try
        {
            RenderSnapshot(AppServices.Conversation.GetSnapshot());
            RenderLearning(AppServices.Vocabulary.GetSnapshot());
            if (!_learningLoadNoticeShown
                && AppServices.VocabularyLoadResult is { Success: false } load)
            {
                _learningLoadNoticeShown = true;
                ShowMessage(
                    load.Status == VocabularyPersistenceStatus.InvalidFormat
                        ? "Learning database not loaded"
                        : "Learning database unavailable",
                    load.Message ?? "The learning database could not be loaded. No learned phrases were restored.",
                    load.Status == VocabularyPersistenceStatus.Cancelled
                        ? InfoBarSeverity.Informational
                        : InfoBarSeverity.Warning);
            }
        }
        catch (Exception)
        {
            ShowMessage(
                "Assistant unavailable",
                "The conversation history or learned vocabulary could not be loaded. No action was taken.",
                InfoBarSeverity.Error);
        }
    }

    private async void OnSendClick(object sender, RoutedEventArgs e)
    {
        await RunTurnAsync(isCorrection: false);
    }

    private async void OnCorrectClick(object sender, RoutedEventArgs e)
    {
        await RunTurnAsync(isCorrection: true);
    }

    private async Task RunTurnAsync(bool isCorrection)
    {
        if (_busy || _learningBusy)
        {
            return;
        }

        var input = InputBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            ShowMessage(
                "Enter a message",
                "Type a message before sending. Empty input is not sent to the language engine.",
                InfoBarSeverity.Informational);
            InputBox.Focus(FocusState.Programmatic);
            return;
        }

        using var cts = new CancellationTokenSource();
        _requestCts = cts;
        SetBusy(true, cancellable: true);
        ProgressText.Text = "Preparing request...";

        try
        {
            var progress = new Progress<ConversationProgress>(OnProgress);
            var turn = isCorrection
                ? await AppServices.Conversation.SendCorrectionAsync(input, progress, cts.Token)
                : await AppServices.Conversation.SendAsync(input, progress, cts.Token);

            RenderSnapshot(turn.Snapshot);
            var result = turn.Interaction;
            if (result.Success && result.Envelope is not null)
            {
                InputBox.Text = string.Empty;
                var hasProposal = result.Envelope.Outcome == LanguageOutcome.ReadyForPlanning
                    && result.Envelope.ProposedPlan is not null;
                var message = hasProposal
                    ? "A proposed operation card was added below and clearly marked NOT executed."
                    : "A text reply was added below; no operation was proposed.";
                if (result.IsCorrection)
                {
                    message = "Correction applied to the conversation. " + message;
                    if (result.Envelope.Outcome != LanguageOutcome.Unknown
                        && !string.IsNullOrWhiteSpace(result.Envelope.IntentId))
                    {
                        _lastCorrectionInput = input;
                        _lastCorrectionIntentId = result.Envelope.IntentId;
                    }
                }

                if (result.SessionExpired)
                {
                    message = "The previous conversation context expired after inactivity and a new session started. " + message;
                }

                ShowMessage(result.IsCorrection ? "Correction interpreted" : "Reply ready", message, InfoBarSeverity.Success);
            }
            else
            {
                var (title, severity) = result.Status switch
                {
                    LanguageInteractionStatus.Cancelled => ("Request cancelled", InfoBarSeverity.Informational),
                    LanguageInteractionStatus.InvalidInput => ("Message not sent", InfoBarSeverity.Warning),
                    LanguageInteractionStatus.TimedOut => ("Interpretation timed out", InfoBarSeverity.Warning),
                    _ => ("Interpretation failed", InfoBarSeverity.Warning)
                };
                var message = result.Message ?? "No reply was added to the conversation.";
                if (result.SessionReset)
                {
                    message = "The conversation session was reset. " + message;
                }

                if (result.SessionExpired)
                {
                    message = "The previous conversation context expired. " + message;
                }

                ShowMessage(title, message, severity);
            }
        }
        catch (Exception)
        {
            ShowMessage(
                "Conversation unavailable",
                "The conversation service could not complete the request. No action was taken.",
                InfoBarSeverity.Error);
        }
        finally
        {
            if (ReferenceEquals(_requestCts, cts))
            {
                _requestCts = null;
            }

            SetBusy(false);
        }
    }

    private void OnProgress(ConversationProgress progress)
    {
        if (!_busy || string.IsNullOrWhiteSpace(progress.Message))
        {
            return;
        }

        ProgressText.Text = progress.Message;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_requestCts is null || _requestCts.IsCancellationRequested)
        {
            return;
        }

        _requestCts.Cancel();
        CancelButton.IsEnabled = false;
        ProgressText.Text = "Cancellation requested...";
    }

    private async void OnAbandonClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _learningBusy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var outcome = await AppServices.Conversation.AbandonPendingAsync();
            RenderSnapshot(outcome.Snapshot);
            var action = outcome.Action;
            if (action.Status == LanguageSessionActionStatus.Abandoned)
            {
                ShowMessage(
                    "Clarification abandoned",
                    action.Message ?? "The pending clarification was abandoned; the session remains active.",
                    InfoBarSeverity.Informational);
            }
            else if (action.Success)
            {
                ShowMessage(
                    "Nothing to abandon",
                    action.Message ?? "There is no pending clarification to abandon.",
                    InfoBarSeverity.Informational);
            }
            else
            {
                ShowMessage(
                    "Abandon failed",
                    action.Message ?? "The pending clarification could not be abandoned.",
                    InfoBarSeverity.Warning);
            }
        }
        catch (Exception)
        {
            ShowMessage(
                "Abandon failed",
                "The pending clarification could not be abandoned. No action was taken.",
                InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _learningBusy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var snapshot = await AppServices.Conversation.ResetAsync();
            _lastCorrectionInput = null;
            _lastCorrectionIntentId = null;
            RenderSnapshot(snapshot);
            ShowMessage(
                "Session reset",
                "The conversation history was cleared and the next message starts a fresh session.",
                InfoBarSeverity.Informational);
        }
        catch (Exception)
        {
            ShowMessage(
                "Reset failed",
                "The conversation session and history could not be reset.",
                InfoBarSeverity.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnRecordSuggestionClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _learningBusy)
        {
            return;
        }

        var input = PhraseBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            ShowMessage(
                "Enter a phrase",
                "Type a phrase before recording it as a suggestion. No learning state changed.",
                InfoBarSeverity.Warning);
            PhraseBox.Focus(FocusState.Programmatic);
            return;
        }

        var intentId = (IntentCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrWhiteSpace(intentId))
        {
            ShowMessage(
                "Select an intent",
                "Choose a target intent before recording the suggestion. No learning state changed.",
                InfoBarSeverity.Warning);
            IntentCombo.Focus(FocusState.Programmatic);
            return;
        }

        var result = await RunLearningAsync(
            () => AppServices.Vocabulary.RecordCorrectionAsync(input, null, intentId));
        if (result is { Success: true })
        {
            PhraseBox.Text = string.Empty;
        }
    }

    private async void OnLearnCorrectionClick(object sender, RoutedEventArgs e)
    {
        var input = _lastCorrectionInput;
        var intentId = _lastCorrectionIntentId;
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(intentId))
        {
            ShowMessage(
                "No correction to learn",
                "Send an explicit correction that resolves to a known intent first. No learning state changed.",
                InfoBarSeverity.Informational);
            return;
        }

        await RunLearningAsync(
            () => AppServices.Vocabulary.RecordCorrectionAsync(input, null, intentId));
    }

    private async void OnApproveClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string phrase })
        {
            await RunLearningAsync(() => AppServices.Vocabulary.ApproveAsync(phrase));
        }
    }

    private async void OnRejectClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string phrase })
        {
            await RunLearningAsync(() => AppServices.Vocabulary.RejectAsync(phrase));
        }
    }

    private async void OnForgetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string phrase })
        {
            await RunLearningAsync(() => AppServices.Vocabulary.ForgetAsync(phrase));
        }
    }

    private async Task<VocabularyLearningResult?> RunLearningAsync(
        Func<Task<VocabularyLearningResult>> operation)
    {
        if (_busy || _learningBusy)
        {
            return null;
        }

        _learningBusy = true;
        UpdateLearningAvailability();
        try
        {
            var result = await operation();
            RenderLearning(result.Snapshot);
            ShowLearningResult(result);
            return result;
        }
        catch (Exception)
        {
            ShowMessage(
                "Vocabulary unavailable",
                "The learned vocabulary could not be updated. No learning state changed.",
                InfoBarSeverity.Error);
            return null;
        }
        finally
        {
            _learningBusy = false;
            UpdateLearningAvailability();
        }
    }

    private void PopulateIntentChoices()
    {
        IntentCombo.Items.Clear();
        foreach (var intent in AppServices.Vocabulary.KnownIntents)
        {
            var item = new ComboBoxItem
            {
                Content = $"{intent.Name} ({intent.Id})",
                Tag = intent.Id
            };
            AutomationProperties.SetName(item, $"{intent.Name}, intent {intent.Id}");
            IntentCombo.Items.Add(item);
        }

        if (IntentCombo.Items.Count > 0)
        {
            IntentCombo.SelectedIndex = 0;
        }
    }

    private void RenderLearning(VocabularySnapshot snapshot)
    {
        ReviewPanel.Children.Clear();
        _reviewButtons.Clear();

        if (snapshot.Phrases.Count == 0)
        {
            ReviewPanel.Children.Add(CreateSecondaryText(
                "No learned phrases yet. Record a suggestion above to start the review queue. "
                + "Suggestions and observed phrases cannot affect recognition until you approve them."));
        }
        else
        {
            foreach (var entry in snapshot.Phrases)
            {
                var row = new StackPanel { Spacing = 4 };
                row.Children.Add(CreateBodyText($"\"{entry.Phrase}\" -> {entry.IntentId}"));
                var effect = entry.State switch
                {
                    VocabularyLearningState.Approved =>
                        "Approved: may influence recognition only as a declarative intent hint; it still never executes anything.",
                    VocabularyLearningState.Rejected =>
                        "Rejected: does not affect recognition unless you explicitly approve it again.",
                    VocabularyLearningState.Observed =>
                        "Observed: still awaiting explicit approval and cannot affect recognition.",
                    _ =>
                        "Suggested: cannot affect recognition until explicitly approved."
                };
                row.Children.Add(CreateSecondaryText(
                    $"State: {entry.State}. Observations: {entry.Observations}. "
                    + $"Confidence: {entry.Confidence:0.00}. {effect}"));

                var actions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8
                };
                var preview = AccessiblePreview(entry.Phrase);
                var approve = CreateReviewButton(
                    "Approve",
                    $"Approve learned phrase {preview} for intent {entry.IntentId}",
                    entry.Phrase,
                    OnApproveClick);
                var reject = CreateReviewButton(
                    "Reject",
                    $"Reject learned phrase {preview} for intent {entry.IntentId}",
                    entry.Phrase,
                    OnRejectClick);
                var forget = CreateReviewButton(
                    "Forget",
                    $"Forget learned phrase {preview} for intent {entry.IntentId}",
                    entry.Phrase,
                    OnForgetClick);
                actions.Children.Add(approve);
                actions.Children.Add(reject);
                actions.Children.Add(forget);
                row.Children.Add(actions);

                _reviewButtons.Add((approve, entry.State != VocabularyLearningState.Approved));
                _reviewButtons.Add((reject, entry.State != VocabularyLearningState.Rejected));
                _reviewButtons.Add((forget, true));
                ReviewPanel.Children.Add(row);
            }
        }

        LearningStatusText.Text = BuildLearningStatusText(snapshot);
        UpdateLearningAvailability();
    }

    private static Button CreateReviewButton(
        string content,
        string accessibleName,
        string phrase,
        RoutedEventHandler handler)
    {
        var button = new Button
        {
            Content = content,
            Tag = phrase
        };
        AutomationProperties.SetName(button, accessibleName);
        button.Click += handler;
        return button;
    }

    private static string BuildLearningStatusText(VocabularySnapshot snapshot)
    {
        var approved = snapshot.Phrases.Count(entry => entry.State == VocabularyLearningState.Approved);
        var pending = snapshot.Phrases.Count(entry =>
            entry.State is VocabularyLearningState.Suggested or VocabularyLearningState.Observed);
        var rejected = snapshot.Phrases.Count(entry => entry.State == VocabularyLearningState.Rejected);
        var text = snapshot.Phrases.Count == 0
            ? "Vocabulary status: no learned phrases. Record a suggestion to begin the review queue."
            : $"Vocabulary status: {approved} approved, {pending} awaiting review, {rejected} rejected.";
        var load = AppServices.VocabularyLoadResult;
        if (load is { Success: false })
        {
            text += load.Status == VocabularyPersistenceStatus.InvalidFormat
                ? " The learning database format is unsupported and was not loaded."
                : " The learning database could not be loaded; review state may not persist.";
        }

        return text;
    }

    private void ShowLearningResult(VocabularyLearningResult result)
    {
        if (result.Success)
        {
            ShowMessage(
                result.PersistenceSucceeded ? "Vocabulary updated" : "Vocabulary updated in memory only",
                result.Message ?? "The learned vocabulary was updated.",
                result.PersistenceSucceeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
            return;
        }

        var (title, severity) = result.Status switch
        {
            VocabularyLearningStatus.InvalidInput => ("Vocabulary input invalid", InfoBarSeverity.Warning),
            VocabularyLearningStatus.NotFound => ("Learned phrase not found", InfoBarSeverity.Warning),
            VocabularyLearningStatus.Cancelled => ("Vocabulary change cancelled", InfoBarSeverity.Informational),
            _ => ("Vocabulary update failed", InfoBarSeverity.Error)
        };
        ShowMessage(
            title,
            result.Message ?? "The learned vocabulary was not changed.",
            severity);
    }

    private void UpdateLearningAvailability()
    {
        var idle = !_busy && !_learningBusy;
        IntentCombo.IsEnabled = idle;
        PhraseBox.IsEnabled = idle;
        RecordSuggestionButton.IsEnabled = idle;
        LearnCorrectionButton.IsEnabled = idle
            && !string.IsNullOrEmpty(_lastCorrectionInput)
            && !string.IsNullOrEmpty(_lastCorrectionIntentId);
        foreach (var (button, enabledWhenIdle) in _reviewButtons)
        {
            button.IsEnabled = idle && enabledWhenIdle;
        }
    }

    private void SetBusy(bool busy, bool cancellable = false)
    {
        _busy = busy;
        SendButton.IsEnabled = !busy;
        CorrectButton.IsEnabled = !busy;
        ResetButton.IsEnabled = !busy;
        InputBox.IsEnabled = !busy;
        CancelButton.IsEnabled = busy && cancellable;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ProgressBar.IsIndeterminate = busy;
        if (!busy)
        {
            ProgressText.Text = string.Empty;
        }

        UpdateAbandonButton();
        UpdateLearningAvailability();
    }

    private void UpdateAbandonButton()
    {
        AbandonButton.IsEnabled = !_busy && _snapshot.HasPendingQuestion;
    }

    private void RenderSnapshot(ConversationSnapshot snapshot)
    {
        _snapshot = snapshot;
        ConversationPanel.Children.Clear();

        if (snapshot.Entries.Count == 0)
        {
            ConversationPanel.Children.Add(CreateSecondaryText(
                "No conversation history yet. Send a message to start an offline session. "
                + "Assistant text replies and proposed operation cards appear here; proposed operations are never executed from this page."));
        }
        else
        {
            foreach (var entry in snapshot.Entries)
            {
                ConversationPanel.Children.Add(CreateEntryCard(entry));
            }
        }

        SessionStatusText.Text = BuildStatusText(snapshot);
        UpdateAbandonButton();
    }

    private static Border CreateEntryCard(ConversationEntry entry)
    {
        var content = new StackPanel { Spacing = 6 };
        string accessibleName;

        switch (entry.Kind)
        {
            case ConversationEntryKind.UserMessage:
                var userRole = entry.IsCorrection ? "You (explicit correction)" : "You";
                content.Children.Add(CreateRoleLabel(userRole));
                content.Children.Add(CreateBodyText(entry.Text ?? string.Empty));
                accessibleName = $"{userRole}: {AccessiblePreview(entry.Text)}";
                break;

            case ConversationEntryKind.AssistantReply:
                content.Children.Add(CreateRoleLabel("NOVA reply — text reply only"));
                content.Children.Add(CreateBodyText(entry.Text ?? string.Empty));
                accessibleName = $"NOVA text reply: {AccessiblePreview(entry.Text)}";
                break;

            case ConversationEntryKind.ProposedOperation:
                content.Children.Add(CreateRoleLabel("Proposed operation — NOT executed"));
                content.Children.Add(CreateSecondaryText(
                    "This structured action card is a declarative proposal only. It is not approved or validated; "
                    + "capability registry validation, authorization and exact-plan confirmation are required before anything can run."));
                if (entry.ActionCard is not null)
                {
                    AppendActionCardDetails(content, entry.ActionCard);
                }
                else
                {
                    content.Children.Add(CreateSecondaryText("No action card details were supplied."));
                }

                accessibleName = entry.ActionCard is null
                    ? "Proposed operation, NOT executed"
                    : $"Proposed operation, NOT executed, {entry.ActionCard.Steps.Count} step(s), status {entry.ActionCard.Status}";
                break;

            case ConversationEntryKind.Notice:
                content.Children.Add(CreateRoleLabel("Session notice"));
                content.Children.Add(CreateBodyText(entry.Text ?? string.Empty));
                accessibleName = $"Session notice: {AccessiblePreview(entry.Text)}";
                break;

            default:
                content.Children.Add(CreateRoleLabel("Conversation entry"));
                content.Children.Add(CreateBodyText(entry.Text ?? string.Empty));
                accessibleName = "Conversation entry";
                break;
        }

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["NovaCardStyle"],
            Child = content
        };
        if (entry.Kind == ConversationEntryKind.ProposedOperation)
        {
            card.BorderThickness = new Thickness(2);
        }

        AutomationProperties.SetName(card, accessibleName);
        return card;
    }

    private static void AppendActionCardDetails(StackPanel content, ConversationActionCard card)
    {
        var intentLabel = !string.IsNullOrWhiteSpace(card.IntentName)
            ? card.IntentName
            : card.IntentId ?? "unknown";
        content.Children.Add(CreateSecondaryText(
            $"Proposal {card.ProposalId}  •  Status {card.Status}  •  Confidence {card.Confidence:0.00}  •  Intent {intentLabel}"));

        if (card.Steps.Count == 0)
        {
            content.Children.Add(CreateSecondaryText("No proposed steps were supplied."));
        }
        else
        {
            for (var index = 0; index < card.Steps.Count; index++)
            {
                var step = card.Steps[index];
                content.Children.Add(new TextBlock
                {
                    Text = $"Step {index + 1}: {step.CapabilityId}",
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                });
                content.Children.Add(CreateSecondaryText($"Parameters: {FormatParameters(step.Parameters)}"));
                if (step.Dependencies.Count > 0)
                {
                    content.Children.Add(CreateSecondaryText($"Dependencies: {string.Join(", ", step.Dependencies)}"));
                }

                var claims = new List<string>();
                if (!string.IsNullOrWhiteSpace(step.ClaimedPermission))
                {
                    claims.Add($"claimed permission {step.ClaimedPermission}");
                }

                if (!string.IsNullOrWhiteSpace(step.ClaimedRisk))
                {
                    claims.Add($"claimed risk {step.ClaimedRisk}");
                }

                if (!string.IsNullOrWhiteSpace(step.Precondition))
                {
                    claims.Add($"precondition {step.Precondition}");
                }

                if (!string.IsNullOrWhiteSpace(step.ExpectedOutcome))
                {
                    claims.Add($"expected outcome {step.ExpectedOutcome}");
                }

                if (claims.Count > 0)
                {
                    content.Children.Add(CreateSecondaryText(
                        $"Claims from language configuration (not trusted): {string.Join("; ", claims)}."));
                }
            }
        }

        if (card.MissingInformation.Count > 0)
        {
            content.Children.Add(CreateSecondaryText($"Missing information: {string.Join("; ", card.MissingInformation)}"));
        }

        if (card.Warnings.Count > 0)
        {
            content.Children.Add(CreateSecondaryText($"Warnings: {string.Join("; ", card.Warnings)}"));
        }

        content.Children.Add(CreateSecondaryText(
            "NOT executed. Nothing has run, and this card is not proof of permission, risk or validation."));
    }

    private static string FormatParameters(IReadOnlyDictionary<string, string?> parameters)
    {
        if (parameters.Count == 0)
        {
            return "none";
        }

        var parts = parameters
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => $"{pair.Key}={pair.Value ?? "(none)"}");
        return string.Join(", ", parts);
    }

    private static TextBlock CreateRoleLabel(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        TextWrapping = TextWrapping.Wrap
    };

    private static TextBlock CreateBodyText(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true
    };

    private static TextBlock CreateSecondaryText(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
    };

    private static string AccessiblePreview(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(empty)";
        }

        var normalized = text.ReplaceLineEndings(" ");
        return normalized.Length <= 160 ? normalized : normalized[..160] + "...";
    }

    private string BuildStatusText(ConversationSnapshot snapshot)
    {
        var idleTimeout = FormatIdleTimeout();
        if (snapshot.SessionId is null)
        {
            return $"No conversation session yet. History is session-scoped and kept in memory only; context expires after {idleTimeout} idle.";
        }

        if (snapshot.HasPendingQuestion)
        {
            return $"Session {snapshot.SessionId} is awaiting your answer. Reply below, send a correction, or abandon the clarification. History is in memory only and expires after {idleTimeout} idle.";
        }

        var entryLabel = snapshot.Entries.Count == 1 ? "entry" : "entries";
        return $"Session {snapshot.SessionId} is active with {snapshot.Entries.Count} history {entryLabel}. Send a message, correct it, or reset the session. History is in memory only and expires after {idleTimeout} idle.";
    }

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

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        AssistantInfoBar.Title = title;
        AssistantInfoBar.Message = message;
        AssistantInfoBar.Severity = severity;
        AssistantInfoBar.IsOpen = true;
    }
}
