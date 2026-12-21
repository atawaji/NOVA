using System.Text.Json;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Settings;
using NOVA.Core.Activity;
using NOVA.Core.Settings;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class ActivityServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _logPath;
    private readonly string _settingsDirectory;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));

    public ActivityServiceTests()
    {
        _logPath = Path.Combine(_directory, "activity.jsonl");
        _settingsDirectory = Path.Combine(_directory, "settings");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private async Task<(SettingsService Settings, ActivityService Activity)> CreateAsync()
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings, _clock);
        return (settings, activity);
    }

    [Fact]
    public async Task RecordingRedactsSecretsAndNeverStoresRawValues()
    {
        var (_, activity) = await CreateAsync();
        var draft = new ActivityEventDraft(
            "settings",
            "settings.save",
            ActivityStatus.Succeeded,
            ActivitySeverity.Information,
            Actor: "user",
            TargetSummary: @"Updated C:\Users\Alice\secret.txt with Bearer abc.def.ghi token=topsecret",
            Metadata: new Dictionary<string, string>
            {
                ["password"] = "hunter2",
                ["api_key"] = "sk-1234567890abcdef",
                ["Authorization"] = "Bearer abc.def.ghi",
                ["safe"] = "plain-value",
                ["path"] = @"C:\Users\Alice\Documents\notes.txt",
                ["url"] = "https://user:pass@example.test/resource"
            });

        var recorded = await activity.RecordAsync(draft);

        Assert.True(recorded.Success);
        Assert.NotNull(recorded.Event);
        Assert.DoesNotContain("Alice", recorded.Event!.TargetSummary!);
        Assert.DoesNotContain("abc.def.ghi", recorded.Event.TargetSummary!);
        Assert.DoesNotContain("topsecret", recorded.Event.TargetSummary!);
        Assert.Equal("[REDACTED]", recorded.Event.Metadata!["password"]);
        Assert.Equal("[REDACTED]", recorded.Event.Metadata["api_key"]);
        Assert.Equal("[REDACTED]", recorded.Event.Metadata["Authorization"]);
        Assert.Equal("plain-value", recorded.Event.Metadata["safe"]);
        Assert.Equal("%USERPROFILE%\\Documents\\notes.txt", recorded.Event.Metadata["path"]);
        Assert.Equal("https://[REDACTED]@example.test/resource", recorded.Event.Metadata["url"]);

        var raw = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("hunter2", raw);
        Assert.DoesNotContain("sk-1234567890abcdef", raw);
        Assert.DoesNotContain("abc.def.ghi", raw);
        Assert.DoesNotContain("topsecret", raw);
        Assert.DoesNotContain("Alice", raw);
        Assert.DoesNotContain("user:pass", raw);
    }

    [Fact]
    public async Task TargetSummaryIsOmittedWhenPrivacySettingDisablesIt()
    {
        var (settings, activity) = await CreateAsync();
        await settings.SaveAsync(NovaSettings.CreateDefault() with
        {
            Privacy = new PrivacySettings(IncludeTargetSummaries: false)
        });

        var recorded = await activity.RecordAsync(new ActivityEventDraft(
            "shell",
            "shell.navigation",
            ActivityStatus.Info,
            TargetSummary: "dashboard"));

        Assert.True(recorded.Success);
        Assert.Null(recorded.Event!.TargetSummary);
    }

    [Fact]
    public async Task InvalidDraftsAreRejected()
    {
        var (_, activity) = await CreateAsync();

        var emptyCategory = await activity.RecordAsync(new ActivityEventDraft("", "action", ActivityStatus.Info));
        var emptyAction = await activity.RecordAsync(new ActivityEventDraft("category", " ", ActivityStatus.Info));
        var tooLong = await activity.RecordAsync(new ActivityEventDraft(new string('c', 101), "action", ActivityStatus.Info));

        Assert.False(emptyCategory.Success);
        Assert.False(emptyAction.Success);
        Assert.False(tooLong.Success);
        Assert.False(File.Exists(_logPath));
    }

    [Fact]
    public async Task RetentionRemovesExpiredEventsAndExcessEntries()
    {
        var (settings, activity) = await CreateAsync();
        await settings.SaveAsync(NovaSettings.CreateDefault() with
        {
            Privacy = new PrivacySettings(ActivityRetentionDays: 30, MaxActivityEntries: 100)
        });

        _clock.Now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await activity.RecordAsync(new ActivityEventDraft("test", "old", ActivityStatus.Info));

        _clock.Now = new DateTimeOffset(2026, 2, 15, 0, 0, 0, TimeSpan.Zero);
        var recent = await activity.RecordAsync(new ActivityEventDraft("test", "recent", ActivityStatus.Info));

        var pageAfterRetention = await activity.QueryAsync(new ActivityQuery(MaxItems: 100));
        Assert.Equal(1, pageAfterRetention.TotalCount);
        Assert.Equal(recent.Event!.EventId, Assert.Single(pageAfterRetention.Items).EventId);

        for (var i = 0; i < 105; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await activity.RecordAsync(new ActivityEventDraft("test", $"event-{i}", ActivityStatus.Info));
        }

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 1000));
        Assert.Equal(100, page.TotalCount);
        Assert.Equal(100, page.Items.Count);
        Assert.DoesNotContain(page.Items, item => item.Action == "recent");
        Assert.Equal("event-104", page.Items[0].Action);
        Assert.Equal("event-5", page.Items[^1].Action);
    }

    [Fact]
    public async Task CorruptLinesAreSkippedAndRecoveredOnNextWrite()
    {
        var (_, activity) = await CreateAsync();
        await activity.RecordAsync(new ActivityEventDraft("test", "first", ActivityStatus.Info));
        await File.AppendAllTextAsync(_logPath, "this is not json\n{\"broken\":true}\n\n");

        var page = await activity.QueryAsync(new ActivityQuery());
        Assert.Single(page.Items);
        Assert.Equal(2, page.SkippedCorruptEntries);

        _clock.Advance(TimeSpan.FromSeconds(1));
        var second = await activity.RecordAsync(new ActivityEventDraft("test", "second", ActivityStatus.Info));
        Assert.True(second.Success);

        var repaired = await activity.QueryAsync(new ActivityQuery());
        Assert.Equal(2, repaired.TotalCount);
        Assert.Equal(0, repaired.SkippedCorruptEntries);
        Assert.Equal(["second", "first"], repaired.Items.Select(item => item.Action).ToArray());
    }

    [Fact]
    public async Task ConcurrentWritesProduceUniqueValidEvents()
    {
        var (_, activity) = await CreateAsync();

        var tasks = Enumerable.Range(0, 40)
            .Select(i => activity.RecordAsync(new ActivityEventDraft(
                "concurrent",
                $"action-{i}",
                ActivityStatus.Info,
                Metadata: new Dictionary<string, string> { ["index"] = i.ToString() })))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.True(result.Success));
        Assert.Equal(40, results.Select(result => result.Event!.EventId).Distinct().Count());

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 1000));
        Assert.Equal(40, page.TotalCount);
        Assert.Equal(0, page.SkippedCorruptEntries);
        Assert.Equal(40, page.Items.Count);
        Assert.Equal(40, page.Items.Select(item => item.EventId).Distinct().Count());
    }

    [Fact]
    public async Task QueryFiltersAndReportsTruncation()
    {
        var (_, activity) = await CreateAsync();
        _clock.Now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        await activity.RecordAsync(new ActivityEventDraft("shell", "shell.start", ActivityStatus.Info, ActivitySeverity.Information));
        _clock.Advance(TimeSpan.FromHours(1));
        await activity.RecordAsync(new ActivityEventDraft("settings", "settings.save", ActivityStatus.Succeeded, ActivitySeverity.Information));
        _clock.Advance(TimeSpan.FromHours(1));
        await activity.RecordAsync(new ActivityEventDraft("settings", "settings.save", ActivityStatus.Failed, ActivitySeverity.Error));

        var filtered = await activity.QueryAsync(new ActivityQuery(
            MaxItems: 1,
            Status: ActivityStatus.Succeeded,
            Category: "settings"));

        Assert.Single(filtered.Items);
        Assert.Equal("settings.save", filtered.Items[0].Action);
        Assert.Equal(3, filtered.TotalCount);
        Assert.False(filtered.IsTruncated);

        var truncated = await activity.QueryAsync(new ActivityQuery(MaxItems: 2));
        Assert.Equal(2, truncated.Items.Count);
        Assert.True(truncated.IsTruncated);
        Assert.Equal("settings.save", truncated.Items[0].Action);

        var since = await activity.QueryAsync(new ActivityQuery(
            MaxItems: 10,
            SinceUtc: new DateTimeOffset(2026, 12, 1, 1, 30, 0, TimeSpan.Zero)));
        Assert.Single(since.Items);
    }

    [Fact]
    public async Task ExportPreviewAndExportAreRedactedAndContainValidJsonLines()
    {
        var (_, activity) = await CreateAsync();
        var first = await activity.RecordAsync(new ActivityEventDraft(
            "settings",
            "settings.save",
            ActivityStatus.Succeeded,
            TargetSummary: "token=secret-value",
            Metadata: new Dictionary<string, string> { ["secret"] = "do-not-export", ["safe"] = "ok" }));
        _clock.Advance(TimeSpan.FromMinutes(1));
        await activity.RecordAsync(new ActivityEventDraft("shell", "shell.start", ActivityStatus.Info));

        var preview = await activity.GetExportPreviewAsync();
        Assert.Equal(2, preview.EventCount);
        Assert.NotNull(preview.OldestUtc);
        Assert.NotNull(preview.NewestUtc);
        Assert.Equal(2, preview.Sample.Count);
        Assert.Contains("redacted", preview.RedactionNotice, StringComparison.OrdinalIgnoreCase);

        var exportPath = Path.Combine(_directory, "exports", "diagnostics.jsonl");
        var exported = await activity.ExportAsync(exportPath);

        Assert.True(exported.Success);
        Assert.Equal(exportPath, exported.Path);
        Assert.Equal(2, exported.EventCount);
        var lines = await File.ReadAllLinesAsync(exportPath);
        Assert.Equal(2, lines.Length);
        Assert.DoesNotContain("secret-value", string.Join('\n', lines));
        Assert.DoesNotContain("do-not-export", string.Join('\n', lines));
        using var firstLine = JsonDocument.Parse(lines[0]);
        Assert.Equal(first.Event!.EventId, firstLine.RootElement.GetProperty("eventId").GetString());

        var sameAsLog = await activity.ExportAsync(_logPath);
        Assert.False(sameAsLog.Success);
    }

    [Fact]
    public async Task PreviewOfEmptyLogIsEmptyAndSafe()
    {
        var (_, activity) = await CreateAsync();
        var preview = await activity.GetExportPreviewAsync();

        Assert.Equal(0, preview.EventCount);
        Assert.Null(preview.OldestUtc);
        Assert.Null(preview.NewestUtc);
        Assert.Empty(preview.Sample);
    }

    [Fact]
    public void RedactorLimitsMetadataAndTextLength()
    {
        var metadata = Enumerable.Range(0, 30)
            .ToDictionary(i => $"key-{i}", i => new string('v', 1000));
        var draft = new ActivityEventDraft(
            "test",
            "test.redact",
            ActivityStatus.Info,
            TargetSummary: new string('t', 1000),
            Metadata: metadata);

        var created = ActivityRedactor.CreateEvent(
            draft,
            _clock.GetUtcNow(),
            "event-id",
            "correlation-id");

        Assert.Equal(ActivityRedactor.MaxMetadataEntries, created.Metadata!.Count);
        Assert.Equal(ActivityRedactor.MaxTargetSummaryLength, created.TargetSummary!.Length);
        Assert.All(created.Metadata.Values, value =>
            Assert.True(value.Length <= ActivityRedactor.MaxMetadataValueLength));
        Assert.True(ActivityRedactor.IsSensitiveKey("client_secret"));
        Assert.True(ActivityRedactor.IsSensitiveKey("X-Api-Key"));
        Assert.False(ActivityRedactor.IsSensitiveKey("author"));
        Assert.Equal("[REDACTED]", ActivityRedactor.RedactText("sk-abcdefghijklmnop"));
    }
}

internal sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan delta) => Now += delta;
}
