using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Conversation;
using NOVA.Contracts.Execution;
using NOVA.Services;

namespace NOVA.Pages;

/// <summary>
/// Console inspection and authorization surface. It maps the latest declarative
/// Assistant proposal into an untrusted plan draft, runs registry-backed preflight
/// validation through the shared application service, manages explicit permission
/// grants for the local principal, builds exact-plan review previews and issues
/// single-use confirmation tokens for the reviewed plan before checking the
/// execution gate. Production composition binds only the read-only system information
/// and approved application launch capabilities; other capabilities fail closed and
/// the page never invents plans or invokes adapters.
/// </summary>
public sealed partial class ConsolePage : Page
{
    private const int MaxDisplayedIssues = 50;
    private const string PrincipalId = "local-user";

    private ConversationEntry? _proposalEntry;
    private PlanValidationResult? _validation;
    private PlanExecutionResult? _executionResult;
    private IReadOnlyList<string> _declaredPermissions = Array.Empty<string>();
    private PermissionSnapshot? _permissions;
    private ConfirmationPreview? _preview;
    private ConfirmationGrant? _grant;
    private readonly List<Button> _renderedButtons = [];
    private bool _busy;

    /// <summary>Initializes the console page.</summary>
    public ConsolePage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await RefreshFromConversationAsync();
    }

    private async Task RefreshFromConversationAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            ConsoleInfoBar.IsOpen = false;
            _proposalEntry = null;
            _validation = null;
            _executionResult = null;
            _preview = null;
            _grant = null;
            await LoadAuthorizationStateAsync();

            var snapshot = AppServices.Conversation.GetSnapshot();
            _proposalEntry = FindLatestProposal(snapshot);
            if (_proposalEntry?.ActionCard is null)
            {
                SummaryText.Text =
                    "No proposed operation is available in the current Assistant conversation. " +
                    "Send a request in Assistant to produce a declarative proposal; this page never " +
                    "invents, approves or executes anything on its own. Permission grants can still be reviewed below.";
                RenderEmptyState();
                return;
            }

            var draft = PlanDraft.FromConversationActionCard(_proposalEntry.ActionCard);
            var result = await AppServices.Plans.PreflightAsync(draft, _proposalEntry.CorrelationId);
            _validation = result;
            RenderContent(snapshot);

            var plan = result.Plan;
            SummaryText.Text = result.IsValid && plan is not null
                ? $"Latest proposal validated: {plan.Steps.Count} step(s), risk {FormatRisk(plan.HighestRisk)}, " +
                  $"confirmation {(plan.RequiresConfirmation ? "required" : "not required")}. Not approved and not executed."
                : $"Latest proposal failed preflight validation with {result.Issues.Count} issue(s). " +
                  "The execution gate is disabled and nothing can run.";

            if (!result.IsValid)
            {
                ShowMessage("Preflight failed", result.Message, InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            _validation = null;
            _executionResult = null;
            _preview = null;
            _grant = null;
            SummaryText.Text = "The latest proposal could not be inspected.";
            RenderErrorState(ex.Message);
            ShowMessage(
                "Console unavailable",
                $"Unable to validate the latest proposal: {ex.Message}",
                InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private async Task LoadAuthorizationStateAsync()
    {
        _declaredPermissions = AppServices.Permissions.GetDeclaredPermissions();
        _permissions = await AppServices.Permissions.GetPermissionsAsync(PrincipalId);
    }

    private async Task CheckExecutionGateAsync()
    {
        var plan = _validation?.Plan;
        if (_busy || plan is null)
        {
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            ConsoleInfoBar.IsOpen = false;
            var token = _grant is not null
                && _preview is not null
                && string.Equals(_grant.PlanHash, plan.PlanHash, StringComparison.Ordinal)
                && string.Equals(_grant.PrincipalId, PrincipalId, StringComparison.Ordinal)
                && string.Equals(_preview.PlanHash, plan.PlanHash, StringComparison.Ordinal)
                    ? _grant.Token
                    : null;
            var usedConfirmation = token is not null;
            var result = await AppServices.Plans.ExecuteAsync(
                new PlanExecutionRequest(
                    plan,
                    PrincipalId,
                    _proposalEntry?.CorrelationId,
                    ConfirmationToken: token));
            _executionResult = result;
            if (usedConfirmation)
            {
                // A gate check is the single consumption attempt for the reviewed plan;
                // clear the in-memory token so it is only ever presented once from this page.
                _grant = null;
            }

            RenderContent(AppServices.Conversation.GetSnapshot());

            var isDenied = result.Status == PlanExecutionStatus.Denied;
            ShowMessage(
                isDenied ? "Execution denied" : $"Execution {result.Status}",
                result.Message,
                isDenied ? InfoBarSeverity.Warning : InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            ShowMessage(
                "Execution gate unavailable",
                $"Unable to check the execution gate: {ex.Message}",
                InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private void CreateConfirmationPreview()
    {
        if (_busy)
        {
            return;
        }

        var plan = _validation?.Plan;
        if (plan is null)
        {
            return;
        }

        try
        {
            ConsoleInfoBar.IsOpen = false;
            _preview = AppServices.Confirmations.CreatePreview(plan, PrincipalId);
            _grant = null;
            _executionResult = null;
            RenderContent(AppServices.Conversation.GetSnapshot());
            ShowMessage(
                "Exact-plan preview ready",
                _preview.RequiresConfirmation
                    ? "Review every step, target, scope and consequence before confirming this exact plan."
                    : "This read-only plan does not require confirmation, but explicit permissions are still required.",
                InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            _preview = null;
            _grant = null;
            RenderContent(AppServices.Conversation.GetSnapshot());
            ShowMessage(
                "Preview unavailable",
                $"The exact-plan preview could not be created: {ex.Message}",
                InfoBarSeverity.Error);
        }
    }

    private async Task ConfirmPlanAsync()
    {
        var plan = _validation?.Plan;
        var preview = _preview;
        if (_busy || plan is null || preview is null)
        {
            return;
        }

        if (!string.Equals(preview.PlanHash, plan.PlanHash, StringComparison.Ordinal))
        {
            _preview = null;
            _grant = null;
            RenderContent(AppServices.Conversation.GetSnapshot());
            ShowMessage(
                "Confirmation not issued",
                "The reviewed preview no longer matches this exact plan. Create a new preview before confirming.",
                InfoBarSeverity.Warning);
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            ConsoleInfoBar.IsOpen = false;
            var result = await AppServices.Confirmations.IssueAsync(plan, preview);
            if (result.Succeeded && result.Grant is not null)
            {
                var grant = result.Grant;
                _grant = grant;
                _executionResult = null;
                RenderContent(AppServices.Conversation.GetSnapshot());
                ShowMessage(
                    "Exact-plan confirmation issued",
                    $"Confirmation bound to plan {grant.PlanHash} for {grant.PrincipalId}, " +
                    $"expiring {grant.ExpiresUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}. " +
                    "The opaque token is kept only in memory, is not displayed or logged, and can be used once.",
                    InfoBarSeverity.Success);
            }
            else
            {
                _grant = null;
                RenderContent(AppServices.Conversation.GetSnapshot());
                ShowMessage("Confirmation not issued", result.Message, InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            _grant = null;
            RenderContent(AppServices.Conversation.GetSnapshot());
            ShowMessage(
                "Confirmation not issued",
                $"The confirmation could not be issued: {ex.Message}",
                InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private async Task GrantPermissionAsync(string permission)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            ConsoleInfoBar.IsOpen = false;
            var result = await AppServices.Permissions.GrantAsync(PrincipalId, permission);
            await LoadAuthorizationStateAsync();
            _executionResult = null;
            RenderContent(AppServices.Conversation.GetSnapshot());
            ShowMessage(
                result.Succeeded ? "Permission granted" : "Permission not granted",
                result.Message,
                result.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage(
                "Permission unavailable",
                $"The permission change could not be completed: {ex.Message}",
                InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private async Task RevokePermissionAsync(string permission)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            ConsoleInfoBar.IsOpen = false;
            var result = await AppServices.Permissions.RevokeAsync(PrincipalId, permission);
            await LoadAuthorizationStateAsync();
            _executionResult = null;
            RenderContent(AppServices.Conversation.GetSnapshot());
            ShowMessage(
                result.Succeeded ? "Permission revoked" : "Permission not revoked",
                result.Message,
                result.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage(
                "Permission unavailable",
                $"The permission change could not be completed: {ex.Message}",
                InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        PreflightButton.IsEnabled = !busy;
        GateButton.IsEnabled = !busy && _validation?.Plan is not null;
        foreach (var button in _renderedButtons)
        {
            button.IsEnabled = !busy;
        }
    }

    private static ConversationEntry? FindLatestProposal(ConversationSnapshot snapshot)
    {
        for (var index = snapshot.Entries.Count - 1; index >= 0; index--)
        {
            var entry = snapshot.Entries[index];
            if (entry.Kind == ConversationEntryKind.ProposedOperation && entry.ActionCard is not null)
            {
                return entry;
            }
        }

        return null;
    }

    private void RenderContent(ConversationSnapshot snapshot)
    {
        ConsolePanel.Children.Clear();
        _renderedButtons.Clear();
        if (_proposalEntry?.ActionCard is null)
        {
            RenderEmptyState();
            return;
        }

        AddProposalCard(snapshot);
        AddPreflightCard();
        AddPermissionCard();
        AddConfirmationCard();
        if (_executionResult is not null)
        {
            AddExecutionResultCard();
        }
    }

    private void RenderEmptyState()
    {
        ConsolePanel.Children.Clear();
        _renderedButtons.Clear();
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel("No proposal to inspect"));
        content.Children.Add(CreateBodyText(
            "Open Assistant, send a request that produces a declarative proposed operation, " +
            "then return here to inspect its preflight validation, permissions and confirmation review."));
        content.Children.Add(CreateSecondaryText(
            "This page never invents plans, approves actions automatically or executes capabilities on its own."));
        ConsolePanel.Children.Add(CreateCard(content, "No proposed operation to inspect"));
        AddPermissionCard();
    }

    private void RenderErrorState(string message)
    {
        ConsolePanel.Children.Clear();
        _renderedButtons.Clear();
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel("Proposal inspection unavailable"));
        content.Children.Add(CreateBodyText(
            "The latest proposal could not be validated against the capability registry. No plan was approved or executed."));
        content.Children.Add(CreateSecondaryText($"Diagnostics: {message}"));
        ConsolePanel.Children.Add(CreateCard(content, "Proposal inspection unavailable"));
        AddPermissionCard();
    }

    private void AddProposalCard(ConversationSnapshot snapshot)
    {
        var entry = _proposalEntry!;
        var card = entry.ActionCard!;
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel("Proposed operation - NOT executed, NOT validated"));
        var intentLabel = !string.IsNullOrWhiteSpace(card.IntentName)
            ? card.IntentName
            : card.IntentId ?? "unknown";
        content.Children.Add(CreateSecondaryText(
            $"Proposal {card.ProposalId}  |  Status {card.Status}  |  " +
            $"Confidence {card.Confidence.ToString("0.00", CultureInfo.InvariantCulture)}  |  Intent {intentLabel}"));
        content.Children.Add(CreateSecondaryText(
            $"Conversation session {snapshot.SessionId ?? "(none)"}  |  Entry sequence {entry.Sequence}  |  " +
            $"Responded {entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}"));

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
                    Text = $"Proposed step {index + 1}: {step.CapabilityId}",
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                });
                content.Children.Add(CreateSecondaryText($"Parameters: {FormatProposalParameters(step.Parameters)}"));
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
            content.Children.Add(CreateSecondaryText(
                $"Missing information: {string.Join("; ", card.MissingInformation)}"));
        }

        if (card.Warnings.Count > 0)
        {
            content.Children.Add(CreateSecondaryText(
                $"Warnings: {string.Join("; ", card.Warnings)}"));
        }

        content.Children.Add(CreateSecondaryText(
            "Language output is untrusted. Registry metadata below is authoritative; this proposal carries no approval or execution permission."));
        ConsolePanel.Children.Add(CreateCard(
            content,
            $"Proposed operation, not executed, {card.Steps.Count} step or steps, status {card.Status}"));
    }

    private void AddPreflightCard()
    {
        var validation = _validation;
        if (validation is null)
        {
            return;
        }

        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel(
            $"Preflight validation - {(validation.IsValid ? "PASSED" : "FAILED")}"));
        content.Children.Add(CreateSecondaryText(validation.Message));

        if (!validation.IsValid || validation.Plan is null)
        {
            var issues = validation.Issues.Take(MaxDisplayedIssues).ToArray();
            foreach (var issue in issues)
            {
                var location = new List<string>();
                if (issue.StepIndex is not null)
                {
                    location.Add($"step {issue.StepIndex.Value + 1}");
                }

                if (!string.IsNullOrWhiteSpace(issue.ParameterName))
                {
                    location.Add($"parameter {issue.ParameterName}");
                }

                var suffix = location.Count == 0
                    ? string.Empty
                    : $" ({string.Join(", ", location)})";
                content.Children.Add(CreateSecondaryText($"{issue.Code}{suffix}: {issue.Message}"));
            }

            if (validation.Issues.Count > issues.Length)
            {
                content.Children.Add(CreateSecondaryText(
                    $"...and {validation.Issues.Count - issues.Length} more issue(s)."));
            }

            content.Children.Add(CreateSecondaryText(
                "Preflight failed. The execution gate is disabled for this proposal, and no step has run."));
            ConsolePanel.Children.Add(CreateCard(
                content,
                $"Preflight validation failed, {validation.Issues.Count} issue or issues"));
            return;
        }

        var plan = validation.Plan;
        content.Children.Add(CreateSecondaryText($"Plan hash: {plan.PlanHash}"));
        content.Children.Add(CreateSecondaryText(
            $"Schema version {plan.SchemaVersion}  |  Steps {plan.Steps.Count}  |  " +
            $"Risk {FormatRisk(plan.HighestRisk)}  |  " +
            $"Confirmation {(plan.RequiresConfirmation ? "required" : "not required")}"));
        content.Children.Add(CreateSecondaryText(
            $"Required permissions: {(plan.RequiredPermissions.Count == 0 ? "none" : string.Join(", ", plan.RequiredPermissions))}"));

        foreach (var step in plan.Steps)
        {
            var descriptor = step.Descriptor;
            content.Children.Add(new TextBlock
            {
                Text = $"Step {step.ExecutionOrder}: {step.StepId} - {descriptor.DisplayName} " +
                       $"({descriptor.Id} v{descriptor.Version})",
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(CreateSecondaryText(
                $"Risk {FormatRisk(descriptor.Risk)}  |  " +
                $"Confirmation {(descriptor.RequiresConfirmation ? "required" : "not required")}  |  " +
                $"Idempotent {(descriptor.IsIdempotent ? "yes" : "no")}  |  " +
                $"Timeout {descriptor.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)} s"));
            content.Children.Add(CreateSecondaryText(
                $"Parameters: {FormatValidatedParameters(step.Parameters)}"));
            if (step.DependsOn.Count > 0)
            {
                content.Children.Add(CreateSecondaryText(
                    $"Depends on: {string.Join(", ", step.DependsOn)}"));
            }

            content.Children.Add(CreateSecondaryText(
                $"Verification strategy: {descriptor.VerificationStrategy}"));
        }

        content.Children.Add(CreateSecondaryText(
            "Preflight is validation only and never runs a step. Authorization is checked separately at the execution gate."));
        ConsolePanel.Children.Add(CreateCard(
            content,
            $"Preflight validation passed, {plan.Steps.Count} step or steps, risk {FormatRisk(plan.HighestRisk)}"));
    }

    private void AddPermissionCard()
    {
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel($"Permissions - principal {PrincipalId}"));
        var snapshot = _permissions;
        if (snapshot is null)
        {
            content.Children.Add(CreateSecondaryText(
                "Permission grants have not been loaded; all permissions are denied by default."));
        }
        else if (!snapshot.LoadSucceeded)
        {
            content.Children.Add(CreateSecondaryText(
                "The permission store is unavailable and all permissions are denied by default. " +
                snapshot.Message));
        }
        else
        {
            var grantedCount = _declaredPermissions.Count(permission => snapshot.HasPermission(permission));
            content.Children.Add(CreateSecondaryText(
                $"{grantedCount} of {_declaredPermissions.Count} declared permission(s) granted. " +
                "Every side-effecting operation also requires its declared permissions explicitly granted."));
        }

        if (_declaredPermissions.Count == 0)
        {
            content.Children.Add(CreateSecondaryText(
                "No permissions are declared by the current capability registry."));
        }
        else
        {
            var planPermissions = _validation?.Plan?.RequiredPermissions ?? Array.Empty<string>();
            foreach (var permission in _declaredPermissions)
            {
                var granted = snapshot?.HasPermission(permission) == true;
                var requiredByPlan = planPermissions.Contains(permission, StringComparer.Ordinal);
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(CreateSecondaryText(
                    $"{permission} - {(granted ? "granted" : "not granted")}" +
                    (requiredByPlan ? " (required by the validated plan)" : string.Empty)));
                var button = new Button
                {
                    Content = granted ? "Revoke" : "Grant",
                    IsEnabled = !_busy
                };
                AutomationProperties.SetName(
                    button,
                    $"{(granted ? "Revoke" : "Grant")} permission {permission}");
                button.Click += async (_, _) =>
                {
                    if (granted)
                    {
                        await RevokePermissionAsync(permission);
                    }
                    else
                    {
                        await GrantPermissionAsync(permission);
                    }
                };
                AddRenderedButton(row, button);
                content.Children.Add(row);
            }
        }

        content.Children.Add(CreateSecondaryText(
            "Explicit grants are stored locally by principal. Unknown permissions and elevation, administrative, credential or secret permissions are rejected and denied by default."));
        ConsolePanel.Children.Add(CreateCard(
            content,
            $"Permissions for principal {PrincipalId}"));
    }

    private void AddConfirmationCard()
    {
        var plan = _validation?.Plan;
        if (plan is null)
        {
            return;
        }

        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel("Exact-plan confirmation review"));
        content.Children.Add(CreateSecondaryText(
            $"Principal {PrincipalId}  |  Plan hash {plan.PlanHash}"));
        content.Children.Add(CreateSecondaryText(
            plan.RequiresConfirmation
                ? "Risk policy requires confirmation bound to this exact canonical plan. Any parameter, step or order change produces a different plan hash and invalidates an earlier review."
                : "This read-only plan does not require confirmation, but explicit permission grants are still required."));

        var preview = _preview;
        if (preview is null
            || !string.Equals(preview.PlanHash, plan.PlanHash, StringComparison.Ordinal))
        {
            var previewButton = new Button
            {
                Content = "Create review preview",
                IsEnabled = !_busy
            };
            AutomationProperties.SetName(previewButton, "Create exact-plan review preview");
            previewButton.Click += (_, _) => CreateConfirmationPreview();
            AddRenderedButton(content, previewButton);
            content.Children.Add(CreateSecondaryText(
                "No review preview has been created for this exact plan yet."));
            ConsolePanel.Children.Add(CreateCard(content, "Exact-plan confirmation review not started"));
            return;
        }

        content.Children.Add(CreateSecondaryText($"Reviewed summary: {preview.Summary}"));
        content.Children.Add(CreateSecondaryText(
            $"Preview principal {preview.PrincipalId}  |  Highest risk {FormatRisk(preview.HighestRisk)}  |  " +
            $"Bulk multi-step scope {(preview.IsMultiStep ? "yes" : "no")}  |  " +
            $"Confirmation {(preview.RequiresConfirmation ? "required" : "not required")}"));
        content.Children.Add(CreateSecondaryText($"Scope: {preview.ScopeSummary}"));

        foreach (var step in preview.Steps)
        {
            content.Children.Add(new TextBlock
            {
                Text = $"Step {step.ExecutionOrder}: {step.StepId} - {step.DisplayName} " +
                       $"({step.CapabilityId} v{step.CapabilityVersion})",
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(CreateSecondaryText($"Action: {step.ActionSummary}"));
            content.Children.Add(CreateSecondaryText($"Target: {step.TargetSummary}"));
            content.Children.Add(CreateSecondaryText($"Exact scope: {step.ScopeSummary}"));
            content.Children.Add(CreateSecondaryText($"Consequences: {step.ConsequencesSummary}"));
            content.Children.Add(CreateSecondaryText(
                $"Reversibility: {(step.Reversibility == ConfirmationReversibility.NoSideEffect ? "no side effect expected" : "side effects may not be reversible")}  |  " +
                $"Risk {FormatRisk(step.Risk)}  |  Confirmation {(step.RequiresConfirmation ? "required" : "not required")}  |  " +
                $"Idempotent {(step.IsIdempotent ? "yes" : "no")}"));
        }

        if (!preview.RequiresConfirmation)
        {
            content.Children.Add(CreateSecondaryText(
                "No confirmation token is issued for this read-only plan."));
            ConsolePanel.Children.Add(CreateCard(content, "Exact-plan review preview, confirmation not required"));
            return;
        }

        var grant = _grant;
        if (grant is null
            || !string.Equals(grant.PlanHash, plan.PlanHash, StringComparison.Ordinal)
            || !string.Equals(grant.PrincipalId, PrincipalId, StringComparison.Ordinal))
        {
            var confirmButton = new Button
            {
                Content = "Confirm exact reviewed plan",
                IsEnabled = !_busy
            };
            AutomationProperties.SetName(confirmButton, "Confirm exact reviewed plan");
            confirmButton.Click += async (_, _) => await ConfirmPlanAsync();
            AddRenderedButton(content, confirmButton);
            content.Children.Add(CreateSecondaryText(
                "Confirming issues a single-use, expiring approval token bound to this exact plan hash and principal. " +
                "The token is held only in memory, is not displayed or logged, and is cleared after one execution-gate check."));
        }
        else
        {
            content.Children.Add(CreateSecondaryText(
                $"Confirmation issued for exact plan {grant.PlanHash} bound to {grant.PrincipalId}  |  " +
                $"Issued {grant.IssuedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  |  " +
                $"Expires {grant.ExpiresUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}"));
            content.Children.Add(CreateSecondaryText(
                "The opaque single-use token is retained only in memory for the next execution-gate check and is not displayed or logged."));
        }

        ConsolePanel.Children.Add(CreateCard(
            content,
            "Exact-plan confirmation review, confirmation " +
            (grant is null ? "not issued" : "issued")));
    }

    private void AddExecutionResultCard()
    {
        var result = _executionResult;
        if (result is null)
        {
            return;
        }

        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(CreateRoleLabel($"Execution gate result - {result.Status}"));
        content.Children.Add(CreateSecondaryText(
            $"Plan hash: {result.PlanHash}  |  Correlation: {result.CorrelationId}"));
        content.Children.Add(CreateSecondaryText(
            $"Error code: {result.ErrorCode ?? "none"}  |  Message: {result.Message}"));
        content.Children.Add(CreateSecondaryText(
            $"Planned steps: {result.PlannedStepCount}  |  Attempted steps: {result.Steps.Count}  |  " +
            $"Retry safe: {(result.IsRetrySafe ? "yes" : "no")}"));

        if (result.Authorization is not null)
        {
            var authorization = result.Authorization;
            content.Children.Add(CreateSecondaryText(
                $"Authorization: {(authorization.IsAllowed ? "allowed" : "denied")}  |  " +
                $"Reason {authorization.ReasonCode}  |  {authorization.Message}"));
            if (authorization.MissingPermissions.Count > 0)
            {
                content.Children.Add(CreateSecondaryText(
                    $"Missing permissions: {string.Join(", ", authorization.MissingPermissions)}"));
            }
        }
        else
        {
            content.Children.Add(CreateSecondaryText("Authorization: not reached."));
        }

        if (result.Steps.Count == 0)
        {
            content.Children.Add(CreateSecondaryText(
                result.Status == PlanExecutionStatus.Denied
                    ? "No step was attempted. Review the authorization reason, explicit permissions and exact-plan confirmation above."
                    : "No step was attempted."));
        }
        else
        {
            foreach (var step in result.Steps)
            {
                var error = string.IsNullOrWhiteSpace(step.ErrorCode)
                    ? string.Empty
                    : $", error {step.ErrorCode}";
                content.Children.Add(CreateSecondaryText(
                    $"Step {step.ExecutionOrder} {step.StepId} ({step.CapabilityId}) - " +
                    $"{step.Status}, verification {step.Verification.Status}{error}"));
            }
        }

        ConsolePanel.Children.Add(CreateCard(
            content,
            $"Execution gate result {result.Status}, {result.Steps.Count} attempted step or steps"));
    }

    private static string FormatProposalParameters(IReadOnlyDictionary<string, string?> parameters)
    {
        if (parameters.Count == 0)
        {
            return "none";
        }

        return string.Join(
            ", ",
            parameters
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value ?? "(none)"}"));
    }

    private static string FormatValidatedParameters(
        IReadOnlyDictionary<string, PlanParameterValue> parameters)
    {
        if (parameters.Count == 0)
        {
            return "none";
        }

        return string.Join(
            ", ",
            parameters
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={FormatValue(pair.Value)}"));
    }

    private static string FormatValue(PlanParameterValue value)
    {
        if (value is null)
        {
            return "(none)";
        }

        return value.Kind switch
        {
            PlanParameterKind.String => value.StringValue ?? "(none)",
            PlanParameterKind.Boolean => value.BooleanValue == true ? "true" : "false",
            PlanParameterKind.Integer => value.IntegerValue?.ToString(CultureInfo.InvariantCulture) ?? "(none)",
            _ => "(unknown)"
        };
    }

    private static string FormatRisk(CapabilityRiskLevel risk) => risk switch
    {
        CapabilityRiskLevel.ReadOnly => "Read-only",
        CapabilityRiskLevel.LowImpactWrite => "Low-impact write",
        CapabilityRiskLevel.Moderate => "Moderate",
        CapabilityRiskLevel.HighImpact => "High-impact",
        CapabilityRiskLevel.Restricted => "Restricted",
        _ => risk.ToString()
    };

    private void AddRenderedButton(StackPanel parent, Button button)
    {
        button.IsEnabled = !_busy;
        _renderedButtons.Add(button);
        parent.Children.Add(button);
    }

    private static Border CreateCard(StackPanel content, string automationName)
    {
        var card = new Border
        {
            Style = (Style)Application.Current.Resources["NovaCardStyle"],
            Child = content
        };
        AutomationProperties.SetName(card, automationName);
        return card;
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
        IsTextSelectionEnabled = true,
        Style = (Style)Application.Current.Resources["NovaSecondaryTextStyle"]
    };

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        ConsoleInfoBar.Title = title;
        ConsoleInfoBar.Message = message;
        ConsoleInfoBar.Severity = severity;
        ConsoleInfoBar.IsOpen = true;
    }

    private async void OnPreflightClick(object sender, RoutedEventArgs e)
    {
        await RefreshFromConversationAsync();
    }

    private async void OnGateClick(object sender, RoutedEventArgs e)
    {
        await CheckExecutionGateAsync();
    }
}
