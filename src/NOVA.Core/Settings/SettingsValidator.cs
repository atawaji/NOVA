using System.Globalization;
using NOVA.Contracts.Settings;
using NOVA.Core.Navigation;

namespace NOVA.Core.Settings;

/// <summary>
/// Validates settings documents before they can become active. Validation is
/// deliberately independent of the UI so every caller enforces the same rules.
/// </summary>
public static class SettingsValidator
{
    /// <summary>Minimum activity retention window in days.</summary>
    public const int MinActivityRetentionDays = 1;

    /// <summary>Maximum activity retention window in days.</summary>
    public const int MaxActivityRetentionDays = 365;

    /// <summary>Minimum retained activity records.</summary>
    public const int MinActivityEntries = 100;

    /// <summary>Maximum retained activity records.</summary>
    public const int MaxActivityEntries = 10_000;

    /// <summary>Maximum number of disabled module identifiers.</summary>
    public const int MaxDisabledModules = 200;

    /// <summary>Validates a settings document.</summary>
    /// <param name="settings">Document to validate; may be null.</param>
    /// <returns>Validation problems; empty when the document is safe to activate.</returns>
    public static SettingsValidationResult Validate(NovaSettings? settings)
    {
        var errors = new List<SettingsValidationError>();
        if (settings is null)
        {
            errors.Add(new SettingsValidationError("settings", "Settings document is missing."));
            return new SettingsValidationResult(errors);
        }

        if (settings.SchemaVersion > NovaSettings.CurrentSchemaVersion)
        {
            errors.Add(new SettingsValidationError(
                "schemaVersion",
                $"Settings schema version {settings.SchemaVersion} is newer than supported version {NovaSettings.CurrentSchemaVersion}."));
        }
        else if (settings.SchemaVersion != NovaSettings.CurrentSchemaVersion)
        {
            errors.Add(new SettingsValidationError(
                "schemaVersion",
                $"Settings schema version {settings.SchemaVersion} is not supported."));
        }

        var normalized = settings.Normalize();

        var startRouteId = normalized.ApplicationSettings.StartRouteId;
        var startRoute = RouteRegistry.Find(startRouteId);
        if (startRoute is null)
        {
            errors.Add(new SettingsValidationError(
                "application.startRouteId",
                $"Start route '{startRouteId}' is not registered."));
        }
        else if (!startRoute.IsEnabled)
        {
            errors.Add(new SettingsValidationError(
                "application.startRouteId",
                $"Start route '{startRouteId}' is disabled in this build."));
        }

        if (!Enum.IsDefined(normalized.AppearanceSettings.Theme))
        {
            errors.Add(new SettingsValidationError("appearance.theme", "Theme value is not supported."));
        }

        if (!Enum.IsDefined(normalized.AppearanceSettings.InterfaceStyle))
        {
            errors.Add(new SettingsValidationError("appearance.interfaceStyle", "Interface style value is not supported."));
        }

        var language = normalized.LanguageSettings;
        if (string.IsNullOrWhiteSpace(language.UiLanguage) || language.UiLanguage.Length > 35)
        {
            errors.Add(new SettingsValidationError("language.uiLanguage", "UI language must be a valid BCP-47 language tag."));
        }
        else
        {
            try
            {
                _ = CultureInfo.GetCultureInfo(language.UiLanguage, predefinedOnly: false);
            }
            catch (CultureNotFoundException)
            {
                errors.Add(new SettingsValidationError(
                    "language.uiLanguage",
                    $"UI language '{language.UiLanguage}' is not recognized."));
            }
        }

        if (!Enum.IsDefined(language.Verbosity))
        {
            errors.Add(new SettingsValidationError("language.verbosity", "Assistant verbosity value is not supported."));
        }

        var privacy = normalized.PrivacySettings;
        if (privacy.ActivityRetentionDays is < MinActivityRetentionDays or > MaxActivityRetentionDays)
        {
            errors.Add(new SettingsValidationError(
                "privacy.activityRetentionDays",
                $"Activity retention must be between {MinActivityRetentionDays} and {MaxActivityRetentionDays} days."));
        }

        if (privacy.MaxActivityEntries is < MinActivityEntries or > MaxActivityEntries)
        {
            errors.Add(new SettingsValidationError(
                "privacy.maxActivityEntries",
                $"Maximum activity entries must be between {MinActivityEntries} and {MaxActivityEntries}."));
        }

        if (!Enum.IsDefined(normalized.DiagnosticsSettings.MinimumLevel))
        {
            errors.Add(new SettingsValidationError("diagnostics.minimumLevel", "Diagnostic level value is not supported."));
        }

        var disabledModules = normalized.ModuleSettings.DisabledModules;
        if (disabledModules.Count > MaxDisabledModules)
        {
            errors.Add(new SettingsValidationError(
                "modules.disabledModuleIds",
                $"At most {MaxDisabledModules} disabled module identifiers may be listed."));
        }

        for (var index = 0; index < disabledModules.Count; index++)
        {
            var moduleId = disabledModules[index];
            if (string.IsNullOrWhiteSpace(moduleId) || moduleId.Length > 100)
            {
                errors.Add(new SettingsValidationError(
                    $"modules.disabledModuleIds[{index}]",
                    "Disabled module identifiers must be non-empty and at most 100 characters."));
            }
        }

        return new SettingsValidationResult(errors);
    }
}
