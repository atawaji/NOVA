using System.Text.Json;
using System.Text.Json.Serialization;
using NOVA.Contracts.Navigation;
using NOVA.Contracts.Settings;
using NOVA.Core.Settings;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task DefaultsAreValidAndUsedWhenNoFilesExist()
    {
        var defaults = NovaSettings.CreateDefault();
        Assert.True(SettingsValidator.Validate(defaults).IsValid);
        Assert.Equal(NovaSettings.CurrentSchemaVersion, defaults.SchemaVersion);

        var service = new SettingsService(_directory);
        var loaded = await service.LoadAsync();

        Assert.Equal(SettingsLoadStatus.Defaults, loaded.Status);
        Assert.Equal(RouteIds.Dashboard, loaded.Settings.ApplicationSettings.StartRouteId);
        Assert.Equal(defaults, loaded.Settings);
    }

    [Fact]
    public async Task SaveRoundTripsNormalizedSettingsAndRaisesChanged()
    {
        var service = new SettingsService(_directory);
        await service.LoadAsync();
        var changed = 0;
        service.Changed += (_, _) => changed++;

        var requested = new NovaSettings(
            Application: new ApplicationSettings(RouteIds.Activity),
            Appearance: new AppearanceSettings(AppTheme.Dark, ReducedMotion: true, InterfaceStyle.Neumorphism),
            Language: new LanguageSettings("en-GB", AssistantVerbosity.Detailed),
            Privacy: new PrivacySettings(7, 250, IncludeTargetSummaries: false),
            Diagnostics: new DiagnosticsSettings(DiagnosticLevel.Warning),
            Modules: new ModuleSettings(["sample.module"]));

        var saved = await service.SaveAsync(requested);
        Assert.True(saved.Success);
        Assert.Empty(saved.Errors);
        Assert.Equal(1, changed);
        Assert.NotNull(saved.Settings.Application);
        Assert.Equal(RouteIds.Activity, service.Current.ApplicationSettings.StartRouteId);

        var reloadedService = new SettingsService(_directory);
        var loaded = await reloadedService.LoadAsync();
        Assert.Equal(SettingsLoadStatus.Loaded, loaded.Status);
        Assert.Equal(RouteIds.Activity, loaded.Settings.ApplicationSettings.StartRouteId);
        Assert.Equal(AppTheme.Dark, loaded.Settings.AppearanceSettings.Theme);
        Assert.True(loaded.Settings.AppearanceSettings.ReducedMotion);
        Assert.Equal(InterfaceStyle.Neumorphism, loaded.Settings.AppearanceSettings.InterfaceStyle);
        Assert.Equal("en-GB", loaded.Settings.LanguageSettings.UiLanguage);
        Assert.Equal(AssistantVerbosity.Detailed, loaded.Settings.LanguageSettings.Verbosity);
        Assert.Equal(7, loaded.Settings.PrivacySettings.ActivityRetentionDays);
        Assert.Equal(250, loaded.Settings.PrivacySettings.MaxActivityEntries);
        Assert.False(loaded.Settings.PrivacySettings.IncludeTargetSummaries);
        Assert.Equal(DiagnosticLevel.Warning, loaded.Settings.DiagnosticsSettings.MinimumLevel);
        Assert.Equal(["sample.module"], loaded.Settings.ModuleSettings.DisabledModules);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(366, 1000)]
    [InlineData(30, 99)]
    [InlineData(30, 10001)]
    public async Task InvalidPrivacyRangesAreRejectedAndDoNotReplaceActiveSettings(int days, int maxEntries)
    {
        var service = new SettingsService(_directory);
        await service.LoadAsync();
        var before = service.Current;

        var invalid = before with { Privacy = new PrivacySettings(days, maxEntries) };
        var result = await service.SaveAsync(invalid);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Field.StartsWith("privacy.", StringComparison.Ordinal));
        Assert.Equal(before, service.Current);
        Assert.False(File.Exists(service.SettingsFilePath));
    }

    [Fact]
    public void InvalidStartRouteThemeLanguageAndModulesAreRejected()
    {
        var invalid = new NovaSettings(
            Application: new ApplicationSettings("missing-route"),
            Appearance: new AppearanceSettings((AppTheme)999, InterfaceStyle: (InterfaceStyle)999),
            Language: new LanguageSettings("not a language!", (AssistantVerbosity)999),
            Diagnostics: new DiagnosticsSettings((DiagnosticLevel)999),
            Modules: new ModuleSettings(["valid", " ", new string('x', 101)]));

        var result = SettingsValidator.Validate(invalid);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Field == "application.startRouteId");
        Assert.Contains(result.Errors, error => error.Field == "appearance.theme");
        Assert.Contains(result.Errors, error => error.Field == "appearance.interfaceStyle");
        Assert.Contains(result.Errors, error => error.Field == "language.uiLanguage");
        Assert.Contains(result.Errors, error => error.Field == "language.verbosity");
        Assert.Contains(result.Errors, error => error.Field == "diagnostics.minimumLevel");
        Assert.Contains(result.Errors, error => error.Field == "modules.disabledModuleIds[1]");
        Assert.Contains(result.Errors, error => error.Field == "modules.disabledModuleIds[2]");
    }

    [Fact]
    public async Task FutureSchemaIsRejectedAndFallsBackToLastKnownGood()
    {
        var service = new SettingsService(_directory);
        var first = NovaSettings.CreateDefault() with
        {
            Appearance = new AppearanceSettings(AppTheme.Dark)
        };
        var second = NovaSettings.CreateDefault() with
        {
            Appearance = new AppearanceSettings(AppTheme.Light)
        };

        Assert.True((await service.SaveAsync(first)).Success);
        Assert.True((await service.SaveAsync(second)).Success);
        Assert.True(File.Exists(service.LastKnownGoodFilePath));

        File.WriteAllText(
            service.SettingsFilePath,
            """{ "schemaVersion": 999, "application": { "startRouteId": "dashboard" } }""");

        var reloaded = new SettingsService(_directory);
        var loaded = await reloaded.LoadAsync();

        Assert.Equal(SettingsLoadStatus.RecoveredFromLastGood, loaded.Status);
        Assert.Equal(AppTheme.Dark, loaded.Settings.AppearanceSettings.Theme);
    }

    [Fact]
    public async Task CorruptPrimaryWithoutBackupFallsBackToDefaults()
    {
        Directory.CreateDirectory(_directory);
        var service = new SettingsService(_directory);
        File.WriteAllText(service.SettingsFilePath, "{ not valid json");

        var loaded = await service.LoadAsync();

        Assert.Equal(SettingsLoadStatus.RejectedPrimary, loaded.Status);
        Assert.Equal(NovaSettings.CreateDefault(), loaded.Settings);
    }

    [Fact]
    public async Task InvalidSavePreservesPreviousFileForRollback()
    {
        var service = new SettingsService(_directory);
        var good = NovaSettings.CreateDefault() with
        {
            Privacy = new PrivacySettings(ActivityRetentionDays: 14, MaxActivityEntries: 500)
        };
        Assert.True((await service.SaveAsync(good)).Success);
        var originalJson = File.ReadAllText(service.SettingsFilePath);

        var invalid = good with { Privacy = new PrivacySettings(ActivityRetentionDays: 0, MaxActivityEntries: 500) };
        var result = await service.SaveAsync(invalid);

        Assert.False(result.Success);
        Assert.Equal(originalJson, File.ReadAllText(service.SettingsFilePath));
        Assert.Equal(14, service.Current.PrivacySettings.ActivityRetentionDays);
        Assert.Equal(good, result.Settings);
    }

    [Fact]
    public async Task ConcurrentUpdatesAreSerializedWithoutLostChanges()
    {
        var service = new SettingsService(_directory);
        await service.LoadAsync();

        var tasks = Enumerable.Range(0, 20)
            .Select(_ => service.UpdateAsync(current =>
                current with
                {
                    Privacy = current.PrivacySettings with
                    {
                        MaxActivityEntries = current.PrivacySettings.MaxActivityEntries + 1
                    }
                }))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.True(result.Success));
        Assert.Equal(1020, service.Current.PrivacySettings.MaxActivityEntries);

        var reloaded = new SettingsService(_directory);
        var loaded = await reloaded.LoadAsync();
        Assert.Equal(SettingsLoadStatus.Loaded, loaded.Status);
        Assert.Equal(1020, loaded.Settings.PrivacySettings.MaxActivityEntries);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task ResetRestoresDefaultsAndPersistsThem()
    {
        var service = new SettingsService(_directory);
        await service.SaveAsync(NovaSettings.CreateDefault() with
        {
            Appearance = new AppearanceSettings(AppTheme.Dark, ReducedMotion: true)
        });

        var reset = await service.ResetAsync();

        Assert.True(reset.Success);
        Assert.Equal(AppTheme.System, service.Current.AppearanceSettings.Theme);
        Assert.False(service.Current.AppearanceSettings.ReducedMotion);
        Assert.Equal(InterfaceStyle.Fluent, service.Current.AppearanceSettings.InterfaceStyle);

        var reloaded = new SettingsService(_directory);
        var loaded = await reloaded.LoadAsync();
        Assert.Equal(SettingsLoadStatus.Loaded, loaded.Status);
        Assert.Equal(NovaSettings.CreateDefault(), loaded.Settings);
    }

    [Fact]
    public async Task SecurityControlsAreMandatoryConstantsAndNotPersistedSettings()
    {
        Assert.True(MandatorySecurityPolicy.ConfirmationRequired);
        Assert.False(MandatorySecurityPolicy.ElevationAllowed);
        Assert.False(MandatorySecurityPolicy.RawShellExecutionAllowed);

        var service = new SettingsService(_directory);
        await service.LoadAsync();
        Assert.False(File.Exists(service.SettingsFilePath));

        await service.SaveAsync(NovaSettings.CreateDefault());
        var savedJson = await File.ReadAllTextAsync(service.SettingsFilePath);

        Assert.DoesNotContain("confirmationRequired", savedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("elevationAllowed", savedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rawShellExecutionAllowed", savedJson, StringComparison.OrdinalIgnoreCase);
        Assert.True(MandatorySecurityPolicy.ConfirmationRequired);
        Assert.False(MandatorySecurityPolicy.ElevationAllowed);
        Assert.False(MandatorySecurityPolicy.RawShellExecutionAllowed);
    }

    [Fact]
    public void EverySupportedInterfaceStyleValidatesAndRoundTripsThroughJson()
    {
        Assert.Equal(Enum.GetValues<InterfaceStyle>(), InterfaceStyles.All);
        foreach (var style in InterfaceStyles.All)
        {
            var settings = NovaSettings.CreateDefault() with
            {
                Appearance = new AppearanceSettings(InterfaceStyle: style)
            };
            Assert.True(SettingsValidator.Validate(settings).IsValid);

            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Converters = { new JsonStringEnumConverter() }
            });
            var roundTripped = JsonSerializer.Deserialize<NovaSettings>(json, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                Converters = { new JsonStringEnumConverter() }
            });
            Assert.Equal(style, roundTripped?.AppearanceSettings.InterfaceStyle);
        }
    }

    [Fact]
    public async Task LegacySettingsWithoutInterfaceStyleLoadAsFluent()
    {
        Directory.CreateDirectory(_directory);
        var service = new SettingsService(_directory);
        await File.WriteAllTextAsync(
            service.SettingsFilePath,
            """
            {
              "schemaVersion": 1,
              "application": { "startRouteId": "dashboard" },
              "appearance": { "theme": "Dark" }
            }
            """);

        var loaded = await service.LoadAsync();

        Assert.Equal(SettingsLoadStatus.Loaded, loaded.Status);
        Assert.Equal(AppTheme.Dark, loaded.Settings.AppearanceSettings.Theme);
        Assert.Equal(InterfaceStyle.Fluent, loaded.Settings.AppearanceSettings.InterfaceStyle);
    }

    [Fact]
    public async Task UnknownJsonPropertiesCannotWeakenSecurityAndAreIgnored()
    {
        Directory.CreateDirectory(_directory);
        var service = new SettingsService(_directory);
        await File.WriteAllTextAsync(
            service.SettingsFilePath,
            """
            {
              "schemaVersion": 1,
              "confirmationRequired": false,
              "elevationAllowed": true,
              "rawShellExecutionAllowed": true,
              "appearance": { "theme": "Dark" }
            }
            """);

        var loaded = await service.LoadAsync();

        Assert.Equal(SettingsLoadStatus.Loaded, loaded.Status);
        Assert.Equal(AppTheme.Dark, loaded.Settings.AppearanceSettings.Theme);
        Assert.True(MandatorySecurityPolicy.ConfirmationRequired);
        Assert.False(MandatorySecurityPolicy.ElevationAllowed);
        Assert.False(MandatorySecurityPolicy.RawShellExecutionAllowed);
    }

    [Fact]
    public void ValidatorRejectsNullAndUnsupportedSchema()
    {
        Assert.False(SettingsValidator.Validate(null).IsValid);
        Assert.False(SettingsValidator.Validate(new NovaSettings(SchemaVersion: 0)).IsValid);
        Assert.False(SettingsValidator.Validate(new NovaSettings(SchemaVersion: 2)).IsValid);
        Assert.True(SettingsValidator.Validate(new NovaSettings()).IsValid);
    }

    [Fact]
    public async Task SavedJsonUsesVersionedCamelCaseDocument()
    {
        var service = new SettingsService(_directory);
        await service.LoadAsync();
        await service.SaveAsync(NovaSettings.CreateDefault());

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(service.SettingsFilePath));
        Assert.Equal(1, document.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("dashboard", document.RootElement.GetProperty("application").GetProperty("startRouteId").GetString());
        Assert.Equal("System", document.RootElement.GetProperty("appearance").GetProperty("theme").GetString());
        Assert.Equal("Fluent", document.RootElement.GetProperty("appearance").GetProperty("interfaceStyle").GetString());
        Assert.False(document.RootElement.TryGetProperty("applicationSettings", out _));
        Assert.False(document.RootElement.TryGetProperty("appearanceSettings", out _));
        Assert.False(document.RootElement.TryGetProperty("languageSettings", out _));
        Assert.False(document.RootElement.TryGetProperty("privacySettings", out _));
        Assert.False(document.RootElement.TryGetProperty("diagnosticsSettings", out _));
        Assert.False(document.RootElement.TryGetProperty("moduleSettings", out _));
        Assert.False(document.RootElement.GetProperty("modules").TryGetProperty("disabledModules", out _));
    }
}
