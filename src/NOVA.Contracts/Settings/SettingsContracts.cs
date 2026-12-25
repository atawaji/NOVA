using System.Text.Json.Serialization;

namespace NOVA.Contracts.Settings;

/// <summary>Application appearance preference.</summary>
public enum AppTheme
{
    /// <summary>Follow the Windows theme.</summary>
    System,

    /// <summary>Use the light theme.</summary>
    Light,

    /// <summary>Use the dark theme.</summary>
    Dark
}

/// <summary>Whole-application interface style.</summary>
public enum InterfaceStyle
{
    /// <summary>Production Fluent look backed by the system theme.</summary>
    Fluent,

    /// <summary>Soft-UI neumorphism: monochrome surfaces with dual-tone edges.</summary>
    Neumorphism,

    /// <summary>Glassmorphism: translucent cards over a colorful backdrop.</summary>
    Glassmorphism,

    /// <summary>Cyber futuristic: dark surfaces with neon accents.</summary>
    Cyber,

    /// <summary>Minimal modern: clean spacing and subtle borders.</summary>
    MinimalModern
}

/// <summary>Ordered list of supported interface styles.</summary>
public static class InterfaceStyles
{
    /// <summary>All styles selectable by the user, in display order.</summary>
    public static readonly IReadOnlyList<InterfaceStyle> All =
    [
        InterfaceStyle.Fluent,
        InterfaceStyle.Neumorphism,
        InterfaceStyle.Glassmorphism,
        InterfaceStyle.Cyber,
        InterfaceStyle.MinimalModern
    ];
}

/// <summary>Assistant response detail preference.</summary>
public enum AssistantVerbosity
{
    /// <summary>Short, direct responses.</summary>
    Concise,

    /// <summary>More explanation and detail.</summary>
    Detailed
}

/// <summary>Minimum severity retained in technical diagnostics.</summary>
public enum DiagnosticLevel
{
    /// <summary>Verbose development diagnostics.</summary>
    Debug,

    /// <summary>Normal operational information.</summary>
    Information,

    /// <summary>Warnings and recoverable problems.</summary>
    Warning,

    /// <summary>Errors only.</summary>
    Error
}

/// <summary>Application and startup settings.</summary>
/// <param name="StartRouteId">Route opened when the shell starts.</param>
public sealed record ApplicationSettings(string StartRouteId = Navigation.RouteIds.Dashboard);

/// <summary>Appearance settings.</summary>
/// <param name="Theme">Requested application theme.</param>
/// <param name="ReducedMotion">Whether decorative animation should be reduced.</param>
/// <param name="InterfaceStyle">Whole-application interface style.</param>
public sealed record AppearanceSettings(
    AppTheme Theme = AppTheme.System,
    bool ReducedMotion = false,
    InterfaceStyle InterfaceStyle = InterfaceStyle.Fluent);

/// <summary>Language and presentation settings.</summary>
/// <param name="UiLanguage">BCP-47 UI language tag.</param>
/// <param name="Verbosity">Assistant response detail preference.</param>
public sealed record LanguageSettings(string UiLanguage = "en-US", AssistantVerbosity Verbosity = AssistantVerbosity.Concise);

/// <summary>Privacy and activity-retention settings.</summary>
/// <param name="ActivityRetentionDays">Number of days activity records are kept (1-365).</param>
/// <param name="MaxActivityEntries">Maximum activity records kept (100-10000).</param>
/// <param name="IncludeTargetSummaries">Whether short sanitized target summaries may be stored.</param>
public sealed record PrivacySettings(
    int ActivityRetentionDays = 30,
    int MaxActivityEntries = 1000,
    bool IncludeTargetSummaries = true);

/// <summary>Technical diagnostic settings.</summary>
/// <param name="MinimumLevel">Minimum diagnostic severity retained.</param>
public sealed record DiagnosticsSettings(DiagnosticLevel MinimumLevel = DiagnosticLevel.Information);

/// <summary>Module and capability enablement settings.</summary>
/// <param name="DisabledModuleIds">Modules explicitly disabled by the user.</param>
public sealed record ModuleSettings(IReadOnlyList<string>? DisabledModuleIds = null)
{
    /// <summary>Disabled module identifiers, never null.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> DisabledModules => DisabledModuleIds ?? [];
}

/// <summary>
/// Versioned, validated NOVA settings document. Security controls are deliberately
/// not represented here: mandatory policy cannot be weakened by configuration.
/// </summary>
/// <param name="SchemaVersion">Settings schema version.</param>
/// <param name="Application">Application and startup settings.</param>
/// <param name="Appearance">Appearance settings.</param>
/// <param name="Language">Language and presentation settings.</param>
/// <param name="Privacy">Privacy and retention settings.</param>
/// <param name="Diagnostics">Diagnostic settings.</param>
/// <param name="Modules">Module enablement settings.</param>
public sealed record NovaSettings(
    int SchemaVersion = NovaSettings.CurrentSchemaVersion,
    ApplicationSettings? Application = null,
    AppearanceSettings? Appearance = null,
    LanguageSettings? Language = null,
    PrivacySettings? Privacy = null,
    DiagnosticsSettings? Diagnostics = null,
    ModuleSettings? Modules = null)
{
    /// <summary>Current settings schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Application settings, defaulted when absent.</summary>
    [JsonIgnore]
    public ApplicationSettings ApplicationSettings => Application ?? new ApplicationSettings();

    /// <summary>Appearance settings, defaulted when absent.</summary>
    [JsonIgnore]
    public AppearanceSettings AppearanceSettings => Appearance ?? new AppearanceSettings();

    /// <summary>Language settings, defaulted when absent.</summary>
    [JsonIgnore]
    public LanguageSettings LanguageSettings => Language ?? new LanguageSettings();

    /// <summary>Privacy settings, defaulted when absent.</summary>
    [JsonIgnore]
    public PrivacySettings PrivacySettings => Privacy ?? new PrivacySettings();

    /// <summary>Diagnostic settings, defaulted when absent.</summary>
    [JsonIgnore]
    public DiagnosticsSettings DiagnosticsSettings => Diagnostics ?? new DiagnosticsSettings();

    /// <summary>Module settings, defaulted when absent.</summary>
    [JsonIgnore]
    public ModuleSettings ModuleSettings => Modules ?? new ModuleSettings();

    /// <summary>Creates the built-in default settings.</summary>
    /// <returns>A fully populated default settings document.</returns>
    public static NovaSettings CreateDefault() => new(
        CurrentSchemaVersion,
        new ApplicationSettings(),
        new AppearanceSettings(),
        new LanguageSettings(),
        new PrivacySettings(),
        new DiagnosticsSettings(),
        new ModuleSettings());

    /// <summary>
    /// Returns a copy with every optional section replaced by a concrete value.
    /// </summary>
    /// <returns>A normalized settings document.</returns>
    public NovaSettings Normalize() => new(
        SchemaVersion,
        ApplicationSettings,
        AppearanceSettings,
        LanguageSettings,
        PrivacySettings,
        DiagnosticsSettings,
        ModuleSettings);
}

/// <summary>
/// Mandatory security policy. These values are constants, not settings: user
/// configuration cannot disable confirmations, elevation controls or the raw-shell ban.
/// </summary>
public static class MandatorySecurityPolicy
{
    /// <summary>Consequential actions always require exact-plan confirmation.</summary>
    public const bool ConfirmationRequired = true;

    /// <summary>NOVA never grants itself elevation.</summary>
    public const bool ElevationAllowed = false;

    /// <summary>Raw command strings from users or language models are never executed.</summary>
    public const bool RawShellExecutionAllowed = false;
}

/// <summary>One validation problem in a settings document.</summary>
/// <param name="Field">Settings field path.</param>
/// <param name="Message">Human-readable problem description.</param>
public sealed record SettingsValidationError(string Field, string Message);

/// <summary>Result of validating a settings document.</summary>
/// <param name="Errors">Validation problems; empty when valid.</param>
public sealed record SettingsValidationResult(IReadOnlyList<SettingsValidationError> Errors)
{
    /// <summary>True when no validation problems were found.</summary>
    public bool IsValid => Errors.Count == 0;
}

/// <summary>How the settings service obtained the active document.</summary>
public enum SettingsLoadStatus
{
    /// <summary>Loaded a valid primary settings file.</summary>
    Loaded,

    /// <summary>Recovered a valid last-known-good file after a primary-file problem.</summary>
    RecoveredFromLastGood,

    /// <summary>No usable file existed; built-in defaults are active.</summary>
    Defaults,

    /// <summary>The primary file was rejected and defaults are active.</summary>
    RejectedPrimary
}

/// <summary>Result of loading settings.</summary>
/// <param name="Settings">Active, validated settings.</param>
/// <param name="Status">How the active settings were obtained.</param>
/// <param name="Message">Optional diagnostic message; never contains file contents.</param>
public sealed record SettingsLoadResult(NovaSettings Settings, SettingsLoadStatus Status, string? Message);

/// <summary>Result of saving settings.</summary>
/// <param name="Success">True when the document was validated and written.</param>
/// <param name="Errors">Validation or I/O problems.</param>
/// <param name="Settings">Settings that remain active after the operation.</param>
public sealed record SettingsSaveResult(
    bool Success,
    IReadOnlyList<SettingsValidationError> Errors,
    NovaSettings Settings);

/// <summary>Raised after settings are successfully saved and become active.</summary>
/// <param name="settings">Newly active settings.</param>
public sealed class SettingsChangedEventArgs(NovaSettings settings) : EventArgs
{
    /// <summary>Newly active settings.</summary>
    public NovaSettings Settings { get; } = settings;
}
