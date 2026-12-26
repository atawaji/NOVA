using NOVA.Contracts.Activity;
using NOVA.Contracts.Automation;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Contracts.Language;
using NOVA.Contracts.Learning;
using NOVA.Contracts.Navigation;
using NOVA.Contracts.Settings;
using NOVA.Contracts.Windows;
using NOVA.Core.Activity;
using NOVA.Core.Authorization;
using NOVA.Core.Capabilities;
using NOVA.Core.Conversation;
using NOVA.Core.Execution;
using NOVA.Core.Language;
using NOVA.Core.Learning;
using NOVA.Core.Navigation;
using NOVA.Core.Settings;
using NOVA.Language;
using NOVA.PowerShell;
using NOVA.Windows;
using NOVA.Windows.Capabilities;

namespace NOVA.Services;

/// <summary>
/// Application composition root. It creates the core services once, wires the
/// default local data paths and coordinates activity recording around shell actions.
/// Pages and views depend on this root rather than touching files or processes.
/// </summary>
public static class AppServices
{
    private static bool _initialized;
    private static PowerShellProbeEchoCapability? _powerShellProbe;

    /// <summary>Active navigation service.</summary>
    public static NavigationService Navigation { get; private set; } = null!;

    /// <summary>Active settings service.</summary>
    public static SettingsService Settings { get; private set; } = null!;

    /// <summary>Active activity service.</summary>
    public static ActivityService Activity { get; private set; } = null!;

    /// <summary>Application language interpretation service (declarative results only).</summary>
    public static LanguageInterpretationService Language { get; private set; } = null!;

    /// <summary>Assistant conversation service with in-memory session history and action cards.</summary>
    public static ConversationService Conversation { get; private set; } = null!;

    /// <summary>Review-gated vocabulary learning service backed by the local learning database.</summary>
    public static VocabularyLearningService Vocabulary { get; private set; } = null!;

    /// <summary>Read-only capability metadata registry loaded from built-ins and local manifests.</summary>
    public static CapabilityRegistry Capabilities { get; private set; } = null!;

    /// <summary>Outcome of the most recent capability manifest load.</summary>
    public static CapabilityRegistryLoadResult CapabilitiesLoadResult { get; private set; } = null!;

    /// <summary>Explicit permission grants backed by the local authorization database.</summary>
    public static PermissionService Permissions { get; private set; } = null!;

    /// <summary>Exact-plan review previews and single-use expiring confirmation tokens.</summary>
    public static ConfirmationService Confirmations { get; private set; } = null!;

    /// <summary>
    /// Plan validation and authorized-execution service. Production composition uses the
    /// deny-by-default authorization policy, persistent permissions, exact-plan
    /// confirmations, the F09 Windows capability bindings for read-only system
    /// information and approved application launch, and a lazily created compiled
    /// PowerShell host binding for the side-effect-free host probe capability; remaining
    /// capabilities fail closed at the implementation gate.
    /// </summary>
    public static PlanPipelineService Plans { get; private set; } = null!;

    /// <summary>OS capability detection report for the Windows integration layer.</summary>
    public static OperatingSystemCapabilityDetector OperatingSystemCapabilities { get; private set; } = null!;

    /// <summary>Read-only system information adapter.</summary>
    public static ISystemInfoAdapter SystemInfo { get; private set; } = null!;

    /// <summary>Application lifecycle adapter for approved resolved executables.</summary>
    public static IApplicationLifecycleAdapter ApplicationLifecycle { get; private set; } = null!;

    /// <summary>Bounded shell integration adapter for known user folders.</summary>
    public static IShellIntegrationAdapter ShellIntegration { get; private set; } = null!;

    /// <summary>Bounded local notification adapter.</summary>
    public static INotificationAdapter Notifications { get; private set; } = null!;

    /// <summary>Approved application identifier resolver.</summary>
    public static IApplicationResolver ApplicationCatalog { get; private set; } = null!;

    /// <summary>Outcome of the initial vocabulary learning database load.</summary>
    public static VocabularyPersistenceResult VocabularyLoadResult { get; private set; } = null!;

    /// <summary>Outcome of the initial settings load.</summary>
    public static SettingsLoadResult SettingsLoadResult { get; private set; } = null!;

    /// <summary>Application-local data directory under %LOCALAPPDATA%\NOVA.</summary>
    public static string DataDirectory { get; private set; } = string.Empty;

    /// <summary>Directory used for user-requested diagnostic exports.</summary>
    public static string ExportDirectory => Path.Combine(DataDirectory, "exports");

    /// <summary>Initializes the composition root. Safe to call more than once.</summary>
    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        DataDirectory = Path.Combine(localAppData, "NOVA");

        // Local verification hook: allows smoke tests to use an isolated data directory.
        var dataOverride = Environment.GetEnvironmentVariable("NOVA_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(dataOverride))
        {
            try
            {
                DataDirectory = Path.GetFullPath(dataOverride);
            }
            catch (Exception)
            {
                // Invalid override falls back to the normal per-user location.
            }
        }

        Settings = new SettingsService(Path.Combine(DataDirectory, "settings"));
        try
        {
            SettingsLoadResult = Settings.LoadAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            SettingsLoadResult = new SettingsLoadResult(
                NovaSettings.CreateDefault(),
                SettingsLoadStatus.Defaults,
                "Settings could not be loaded; built-in defaults are active.");
        }

        Navigation = new NavigationService();
        var startRoute = Settings.Current.ApplicationSettings.StartRouteId;
        if (!Navigation.Navigate(startRoute).Success)
        {
            Navigation.Navigate(RouteIds.Dashboard);
        }

        Activity = new ActivityService(Path.Combine(DataDirectory, "activity.jsonl"), Settings);
        Capabilities = new CapabilityRegistry(Path.Combine(DataDirectory, "capabilities"), Activity);
        try
        {
            CapabilitiesLoadResult = Capabilities.LoadManifestsAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            var snapshot = Capabilities.GetSnapshot();
            var builtInCount = snapshot.Entries.Count;
            CapabilitiesLoadResult = new CapabilityRegistryLoadResult(
                false,
                builtInCount,
                0,
                builtInCount,
                snapshot.Entries.Count(entry => !entry.IsEnabled),
                0,
                [
                    new CapabilityManifestIssue(
                        "capabilities.load_failed",
                        CapabilityManifestIssueSeverity.Error,
                        "registry",
                        "Capability manifests could not be loaded.")
                ],
                "Capability manifests could not be loaded; built-in metadata is active.");
        }

        var languageAdapter = CieLanguageService.CreateDefault();
        Language = new LanguageInterpretationService(
            languageAdapter,
            Activity);
        Conversation = new ConversationService(Language);
        Permissions = new PermissionService(
            Capabilities,
            new SqlitePermissionStore(Path.Combine(DataDirectory, "authorization", "permissions.db")),
            Activity);
        Confirmations = new ConfirmationService(activity: Activity);
        OperatingSystemCapabilities = new OperatingSystemCapabilityDetector();
        SystemInfo = new WindowsSystemInfoAdapter();
        ApplicationLifecycle = new WindowsApplicationLifecycleAdapter();
        ShellIntegration = new WindowsShellIntegrationAdapter();
        Notifications = new WindowsNotificationAdapter();
        ApplicationCatalog = new WindowsApplicationCatalog();
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(new SystemInfoCapability(SystemInfo));
        implementations.Register(new ApplicationLaunchCapability(ApplicationCatalog, ApplicationLifecycle));
        _powerShellProbe = new PowerShellProbeEchoCapability(CreatePowerShellProbeHost);
        implementations.Register(_powerShellProbe);
        Plans = new PlanPipelineService(
            Capabilities,
            authorizer: new PlanAuthorizer(Permissions, Confirmations, activity: Activity),
            implementations: implementations,
            activity: Activity);
        Vocabulary = new VocabularyLearningService(
            languageAdapter,
            Activity,
            Path.Combine(DataDirectory, "learning", "vocabulary.db"));
        VocabularyLoadResult = Vocabulary.LoadAsync().GetAwaiter().GetResult();

        RecordActivityAsync(new ActivityEventDraft(
            "shell",
            "shell.start",
            ActivityStatus.Succeeded,
            ActivitySeverity.Information,
            Actor: "system",
            TargetSummary: "NOVA desktop shell",
            Metadata: new Dictionary<string, string>
            {
                ["settingsStatus"] = SettingsLoadResult.Status.ToString()
            })).GetAwaiter().GetResult();

        _initialized = true;
    }

    /// <summary>Records a navigation event without exposing raw content.</summary>
    /// <param name="routeId">Route that became current.</param>
    /// <returns>The record task.</returns>
    public static Task RecordNavigationAsync(string routeId) =>
        RecordActivityAsync(new ActivityEventDraft(
            "shell",
            "shell.navigation",
            ActivityStatus.Succeeded,
            ActivitySeverity.Information,
            Actor: "user",
            TargetSummary: routeId));

    /// <summary>Validates, saves and audits a settings update.</summary>
    /// <param name="settings">Settings document to save.</param>
    /// <returns>The save outcome.</returns>
    public static async Task<SettingsSaveResult> SaveSettingsAsync(NovaSettings settings)
    {
        var result = await Settings.SaveAsync(settings).ConfigureAwait(false);
        await RecordActivityAsync(new ActivityEventDraft(
            "settings",
            "settings.save",
            result.Success ? ActivityStatus.Succeeded : ActivityStatus.Denied,
            result.Success ? ActivitySeverity.Information : ActivitySeverity.Warning,
            Actor: "user",
            TargetSummary: "application settings",
            Metadata: result.Success
                ? new Dictionary<string, string> { ["validation"] = "passed" }
                : new Dictionary<string, string>
                {
                    ["validation"] = "failed",
                    ["errorCount"] = result.Errors.Count.ToString()
                })).ConfigureAwait(false);
        return result;
    }

    /// <summary>Restores defaults and audits the reset.</summary>
    /// <returns>The save outcome.</returns>
    public static async Task<SettingsSaveResult> ResetSettingsAsync()
    {
        var result = await Settings.ResetAsync().ConfigureAwait(false);
        await RecordActivityAsync(new ActivityEventDraft(
            "settings",
            "settings.reset",
            result.Success ? ActivityStatus.Succeeded : ActivityStatus.Failed,
            result.Success ? ActivitySeverity.Information : ActivitySeverity.Error,
            Actor: "user",
            TargetSummary: "application settings")).ConfigureAwait(false);
        return result;
    }

    /// <summary>Reloads declarative capability manifests and returns the outcome.</summary>
    /// <returns>The load outcome.</returns>
    public static async Task<CapabilityRegistryLoadResult> ReloadCapabilitiesAsync()
    {
        CapabilitiesLoadResult = await Capabilities.LoadManifestsAsync().ConfigureAwait(false);
        return CapabilitiesLoadResult;
    }

    /// <summary>Builds a timestamped export path under the app data directory.</summary>
    /// <returns>Destination file path for a diagnostic export.</returns>
    public static string CreateDiagnosticExportPath() =>
        Path.Combine(ExportDirectory, $"nova-diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");

    /// <summary>Writes a diagnostic export and audits the attempt.</summary>
    /// <param name="destinationPath">Destination path.</param>
    /// <returns>The export outcome.</returns>
    public static async Task<DiagnosticExportResult> ExportDiagnosticsAsync(string destinationPath)
    {
        var result = await Activity.ExportAsync(destinationPath).ConfigureAwait(false);
        await RecordActivityAsync(new ActivityEventDraft(
            "activity",
            "activity.export",
            result.Success ? ActivityStatus.Succeeded : ActivityStatus.Failed,
            result.Success ? ActivitySeverity.Information : ActivitySeverity.Error,
            Actor: "user",
            TargetSummary: "redacted diagnostic export",
            Metadata: result.Success
                ? new Dictionary<string, string> { ["eventCount"] = result.EventCount.ToString() }
                : null)).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Releases the lazily created PowerShell host, if any, so its owned worker
    /// processes and scratch directory are cleaned up when the window closes. Failures
    /// are swallowed because shutdown must never surface raw diagnostics.
    /// </summary>
    /// <returns>Disposal task.</returns>
    public static async Task ShutdownAsync()
    {
        var probe = _powerShellProbe;
        _powerShellProbe = null;
        if (probe is null)
        {
            return;
        }

        try
        {
            await probe.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Shutdown cleanup is best effort and never blocks window closure.
        }
    }

    private static Task<ActivityRecordResult> RecordActivityAsync(ActivityEventDraft draft) =>
        Activity.RecordAsync(draft);

    private static IPowerShellHost CreatePowerShellProbeHost() =>
        new PowerShellHost(
            new PowerShellHostOptions
            {
                WorkerScriptPath = PowerShellHostAssets.DefaultWorkerScriptPath,
                WorkerScriptSha256 = PowerShellHostAssets.PackagedWorkerScriptSha256,
                RequiredPowerShellVersion = PowerShellHostContract.TargetPowerShellVersion
            },
            [PowerShellHostAssets.GetPackagedProbeModule()]);
}
