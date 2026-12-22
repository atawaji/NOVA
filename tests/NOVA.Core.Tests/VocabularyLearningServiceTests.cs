using CIE.Core.Samples;
using Microsoft.Data.Sqlite;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Language;
using NOVA.Contracts.Learning;
using NOVA.Core.Activity;
using NOVA.Core.Learning;
using NOVA.Core.Settings;
using NOVA.Language;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class VocabularyLearningServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _logPath;
    private readonly string _settingsDirectory;
    private readonly string _learningDirectory;
    private readonly string _databasePath;
    private readonly List<IDisposable> _disposables = [];
    private readonly List<VocabularyLearningService> _services = [];

    public VocabularyLearningServiceTests()
    {
        _logPath = Path.Combine(_directory, "activity.jsonl");
        _settingsDirectory = Path.Combine(_directory, "settings");
        _learningDirectory = Path.Combine(_directory, "learning");
        _databasePath = Path.Combine(_learningDirectory, "vocabulary.db");
    }

    public void Dispose()
    {
        foreach (var service in _services)
        {
            service.Dispose();
        }

        for (var index = _disposables.Count - 1; index >= 0; index--)
        {
            _disposables[index].Dispose();
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Load_creates_empty_database_and_records_privacy_minimized_event()
    {
        var (service, _, activity) = await CreateServiceAsync();

        var result = await service.LoadAsync();

        Assert.True(result.Success);
        Assert.Equal(VocabularyPersistenceStatus.Loaded, result.Status);
        Assert.Empty(result.Snapshot.Phrases);
        Assert.Empty(result.Snapshot.Corrections);
        Assert.Equal(VocabularySnapshot.CurrentSchemaVersion, result.Snapshot.SchemaVersion);
        Assert.True(File.Exists(_databasePath));

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "learning"));
        var loaded = Assert.Single(page.Items);
        Assert.Equal("learning.store.loaded", loaded.Action);
        Assert.Equal(ActivityStatus.Succeeded, loaded.Status);
        Assert.Equal(ActivitySeverity.Information, loaded.Severity);
        Assert.Equal("0", loaded.Metadata!["phraseCount"]);
        Assert.Equal("0", loaded.Metadata["correctionCount"]);
        Assert.Equal("1", loaded.Metadata["schemaVersion"]);
    }

    [Fact]
    public async Task Suggestion_is_persisted_and_only_approved_phrase_affects_recognition()
    {
        var (service, language, activity) = await CreateServiceAsync();
        await service.LoadAsync();
        var session = language.CreateSession();

        var recorded = await service.RecordCorrectionAsync(
            "  Print   My   Grocery   List  ",
            "application.open",
            "system.shutdown");

        Assert.True(recorded.Success);
        Assert.Equal(VocabularyLearningStatus.Succeeded, recorded.Status);
        Assert.True(recorded.PersistenceSucceeded);
        var suggested = Assert.Single(recorded.Snapshot.Phrases);
        Assert.Equal("print my grocery list", suggested.Phrase);
        Assert.Equal("system.shutdown", suggested.IntentId);
        Assert.Equal(VocabularyLearningState.Suggested, suggested.State);
        Assert.Equal(1, suggested.Observations);
        var correction = Assert.Single(recorded.Snapshot.Corrections);
        Assert.Equal("print my grocery list", correction.Input);
        Assert.Equal("application.open", correction.PreviousIntentId);
        Assert.Equal("system.shutdown", correction.CorrectedIntentId);
        Assert.Equal(VocabularyLearningState.Suggested, correction.State);
        Assert.Contains("not affect recognition until you approve", recorded.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Null(service.IntentFor("PRINT   MY GROCERY LIST"));
        var beforeApproval = language.Interpret(session, "print my grocery list");
        Assert.Equal(LanguageOutcome.Unknown, beforeApproval.Outcome);
        Assert.Null(beforeApproval.ProposedPlan);

        var approved = await service.ApproveAsync("PRINT   MY   GROCERY   LIST");

        Assert.True(approved.Success);
        Assert.True(approved.PersistenceSucceeded);
        Assert.Equal(VocabularyLearningState.Approved, Assert.Single(approved.Snapshot.Phrases).State);
        Assert.Equal("system.shutdown", service.IntentFor("print my grocery list"));
        var recognized = language.Interpret(session, "print my grocery list");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, recognized.Outcome);
        var plan = Assert.IsType<PlanProposal>(recognized.ProposedPlan);
        Assert.Equal("system.shutdown", Assert.Single(plan.Steps).CapabilityId);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "learning"));
        Assert.Contains(page.Items, item => item.Action == "learning.correction.recorded" && item.Status == ActivityStatus.Succeeded);
        Assert.Contains(page.Items, item => item.Action == "learning.phrase.approved" && item.Status == ActivityStatus.Succeeded);
        var raw = await File.ReadAllTextAsync(_logPath);
        Assert.DoesNotContain("grocery", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("print my grocery list", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("application.open", raw, StringComparison.OrdinalIgnoreCase);
        foreach (var item in page.Items)
        {
            Assert.DoesNotContain("grocery", item.TargetSummary ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(item.Metadata ?? new Dictionary<string, string>(),
                pair => pair.Value.Contains("grocery", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Approved_vocabulary_and_corrections_survive_restart()
    {
        var (service, language, _) = await CreateServiceAsync();
        await service.LoadAsync();
        Assert.True((await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);
        Assert.True((await service.ApproveAsync("print my grocery list")).Success);

        // Recording the same mapping again preserves explicit approval and
        // increments observation evidence.
        var repeated = await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown");
        Assert.True(repeated.Success);
        Assert.Equal(VocabularyLearningState.Approved, Assert.Single(repeated.Snapshot.Phrases).State);
        Assert.Equal(2, Assert.Single(repeated.Snapshot.Phrases).Observations);
        Assert.Equal(2, repeated.Snapshot.Corrections.Count);
        service.Dispose();
        _services.Remove(service);

        var (restarted, restartedLanguage, _) = await CreateServiceAsync();
        var loaded = await restarted.LoadAsync();

        Assert.True(loaded.Success);
        Assert.Equal(VocabularyPersistenceStatus.Loaded, loaded.Status);
        var entry = Assert.Single(loaded.Snapshot.Phrases);
        Assert.Equal("print my grocery list", entry.Phrase);
        Assert.Equal("system.shutdown", entry.IntentId);
        Assert.Equal(VocabularyLearningState.Approved, entry.State);
        Assert.Equal(2, entry.Observations);
        Assert.Equal(2, loaded.Snapshot.Corrections.Count);
        var correction = loaded.Snapshot.Corrections[0];
        Assert.Equal("print my grocery list", correction.Input);
        Assert.Equal("system.shutdown", correction.CorrectedIntentId);
        Assert.Equal("system.shutdown", restarted.IntentFor("print my grocery list"));
        var envelope = restartedLanguage.Interpret(restartedLanguage.CreateSession(), "print my grocery list");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, envelope.Outcome);
        Assert.Equal("system.shutdown", envelope.ProposedPlan!.IntentId);
    }

    [Fact]
    public async Task Changing_an_approved_phrase_intent_demotes_it_until_reapproved()
    {
        var (service, language, _) = await CreateServiceAsync();
        await service.LoadAsync();
        var session = language.CreateSession();
        Assert.True((await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);
        Assert.True((await service.ApproveAsync("print my grocery list")).Success);
        Assert.Equal("system.shutdown", language.Interpret(session, "print my grocery list").IntentId);

        var changed = await service.RecordCorrectionAsync("print my grocery list", null, "help");

        Assert.True(changed.Success);
        var entry = Assert.Single(changed.Snapshot.Phrases);
        Assert.Equal("help", entry.IntentId);
        Assert.Equal(VocabularyLearningState.Suggested, entry.State);
        Assert.Equal(1, entry.Observations);
        Assert.Null(service.IntentFor("print my grocery list"));
        Assert.Equal(LanguageOutcome.Unknown, language.Interpret(session, "print my grocery list").Outcome);

        Assert.True((await service.ApproveAsync("print my grocery list")).Success);
        var learned = language.Interpret(session, "print my grocery list");
        Assert.Equal(LanguageOutcome.ReadyForPlanning, learned.Outcome);
        Assert.Equal("help", learned.IntentId);
        Assert.Equal("help", learned.ProposedPlan!.IntentId);
    }

    [Fact]
    public async Task Reject_and_forget_changes_are_persisted_and_roll_back_recognition()
    {
        var (service, language, _) = await CreateServiceAsync();
        await service.LoadAsync();
        var session = language.CreateSession();
        Assert.True((await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);
        Assert.True((await service.ApproveAsync("print my grocery list")).Success);
        Assert.NotNull(language.Interpret(session, "print my grocery list").ProposedPlan);

        var rejected = await service.RejectAsync("print my grocery list");
        Assert.True(rejected.Success);
        Assert.True(rejected.PersistenceSucceeded);
        Assert.Equal(VocabularyLearningState.Rejected, Assert.Single(rejected.Snapshot.Phrases).State);
        Assert.Null(service.IntentFor("print my grocery list"));
        Assert.Equal(LanguageOutcome.Unknown, language.Interpret(session, "print my grocery list").Outcome);

        service.Dispose();
        _services.Remove(service);
        var (restarted, restartedLanguage, _) = await CreateServiceAsync();
        var loaded = await restarted.LoadAsync();
        Assert.True(loaded.Success);
        Assert.Equal(VocabularyLearningState.Rejected, Assert.Single(loaded.Snapshot.Phrases).State);
        Assert.Equal(LanguageOutcome.Unknown,
            restartedLanguage.Interpret(restartedLanguage.CreateSession(), "print my grocery list").Outcome);

        var reapproved = await restarted.ApproveAsync("print my grocery list");
        Assert.True(reapproved.Success);
        Assert.Equal("system.shutdown", restarted.IntentFor("print my grocery list"));

        var forgotten = await restarted.ForgetAsync("print my grocery list");
        Assert.True(forgotten.Success);
        Assert.True(forgotten.PersistenceSucceeded);
        Assert.Empty(forgotten.Snapshot.Phrases);
        Assert.Null(restarted.IntentFor("print my grocery list"));
        Assert.Equal(LanguageOutcome.Unknown,
            restartedLanguage.Interpret(restartedLanguage.CreateSession(), "print my grocery list").Outcome);
        restarted.Dispose();
        _services.Remove(restarted);

        var (afterForget, _, _) = await CreateServiceAsync();
        var reloaded = await afterForget.LoadAsync();
        Assert.True(reloaded.Success);
        Assert.Empty(reloaded.Snapshot.Phrases);
        Assert.Single(reloaded.Snapshot.Corrections);
    }

    [Fact]
    public async Task Corrupt_database_fails_closed_with_empty_vocabulary()
    {
        var (first, _, _) = await CreateServiceAsync();
        await first.LoadAsync();
        Assert.True((await first.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);
        Assert.True((await first.ApproveAsync("print my grocery list")).Success);
        first.Dispose();
        _services.Remove(first);

        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _databasePath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        Directory.CreateDirectory(_learningDirectory);
        await File.WriteAllTextAsync(_databasePath, "this is not a SQLite database");

        var (restarted, language, activity) = await CreateServiceAsync();
        var result = await restarted.LoadAsync();

        Assert.False(result.Success);
        Assert.Contains(result.Status, new[] { VocabularyPersistenceStatus.Failed, VocabularyPersistenceStatus.InvalidFormat });
        Assert.Empty(result.Snapshot.Phrases);
        Assert.Empty(result.Snapshot.Corrections);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.Equal(LanguageOutcome.Unknown, language.Interpret(language.CreateSession(), "print my grocery list").Outcome);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "learning"));
        var failed = Assert.Single(page.Items, item => item.Action == "learning.store.loadFailed");
        Assert.Equal(ActivityStatus.Failed, failed.Status);
        Assert.Equal(ActivitySeverity.Warning, failed.Severity);
        Assert.Equal("storageError", failed.Metadata!["reason"]);
    }

    [Fact]
    public async Task Unsupported_schema_version_fails_closed_and_clears_active_learning()
    {
        var (service, language, activity) = await CreateServiceAsync();
        await service.LoadAsync();
        var session = language.CreateSession();
        Assert.True((await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);
        Assert.True((await service.ApproveAsync("print my grocery list")).Success);
        Assert.NotNull(language.Interpret(session, "print my grocery list").ProposedPlan);

        using (var connection = new SqliteConnection($"Data Source={_databasePath};Mode=ReadWrite;Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 999;";
            command.ExecuteNonQuery();
        }

        var result = await service.LoadAsync();

        Assert.False(result.Success);
        Assert.Equal(VocabularyPersistenceStatus.InvalidFormat, result.Status);
        Assert.Empty(result.Snapshot.Phrases);
        Assert.Empty(result.Snapshot.Corrections);
        Assert.Null(service.IntentFor("print my grocery list"));
        Assert.Equal(LanguageOutcome.Unknown, language.Interpret(session, "print my grocery list").Outcome);
        Assert.Contains("newer schema version", result.Message, StringComparison.OrdinalIgnoreCase);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "learning"));
        var failed = Assert.Single(page.Items, item => item.Action == "learning.store.loadFailed");
        Assert.Equal("unsupportedSchemaVersion", failed.Metadata!["reason"]);
        Assert.Equal("999", failed.Metadata["databaseVersion"]);
        Assert.Equal("1", failed.Metadata["supportedVersion"]);
    }

    [Fact]
    public async Task Persistence_failure_keeps_change_in_memory_and_returns_warning()
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings);
        var language = new CieLanguageService(DemoDomain.Create());
        var blockedPath = Path.Combine(_directory, "blocked-as-directory");
        Directory.CreateDirectory(blockedPath);
        var service = new VocabularyLearningService(language, activity, blockedPath);
        _services.Add(service);

        var recorded = await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown");

        Assert.True(recorded.Success);
        Assert.Equal(VocabularyLearningStatus.Succeeded, recorded.Status);
        Assert.False(recorded.PersistenceSucceeded);
        Assert.Contains("in memory only", recorded.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(VocabularyLearningState.Suggested, Assert.Single(recorded.Snapshot.Phrases).State);

        var approved = await service.ApproveAsync("print my grocery list");
        Assert.True(approved.Success);
        Assert.False(approved.PersistenceSucceeded);
        Assert.Equal("system.shutdown", service.IntentFor("print my grocery list"));
        Assert.NotNull(language.Interpret(language.CreateSession(), "print my grocery list").ProposedPlan);

        var page = await activity.QueryAsync(new ActivityQuery(MaxItems: 20, Category: "learning"));
        Assert.Contains(page.Items, item =>
            item.Action == "learning.store.saveFailed"
            && item.Status == ActivityStatus.Failed
            && item.Severity == ActivitySeverity.Warning
            && item.Metadata!["reason"] == "storageError");
    }

    [Fact]
    public async Task Invalid_inputs_are_rejected_without_mutation()
    {
        var (service, _, _) = await CreateServiceAsync();
        await service.LoadAsync();

        var empty = await service.RecordCorrectionAsync("   ", null, "system.shutdown");
        Assert.False(empty.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, empty.Status);

        var tooLong = await service.RecordCorrectionAsync(new string('a', VocabularyLearningService.MaxPhraseLength + 1), null, "system.shutdown");
        Assert.False(tooLong.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, tooLong.Status);

        var unknownIntent = await service.RecordCorrectionAsync("print my grocery list", null, "not.a.real.intent");
        Assert.False(unknownIntent.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, unknownIntent.Status);

        var malformedIntent = await service.RecordCorrectionAsync("print my grocery list", null, "bad intent!");
        Assert.False(malformedIntent.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, malformedIntent.Status);

        var badPrevious = await service.RecordCorrectionAsync("print my grocery list", "not.a.real.intent", "system.shutdown");
        Assert.False(badPrevious.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, badPrevious.Status);

        var malformedPrevious = await service.RecordCorrectionAsync("print my grocery list", "bad previous", "system.shutdown");
        Assert.False(malformedPrevious.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, malformedPrevious.Status);

        var invalidApprove = await service.ApproveAsync("  ");
        Assert.False(invalidApprove.Success);
        Assert.Equal(VocabularyLearningStatus.InvalidInput, invalidApprove.Status);

        foreach (var result in new[]
        {
            await service.ApproveAsync("unknown phrase"),
            await service.RejectAsync("unknown phrase"),
            await service.ForgetAsync("unknown phrase")
        })
        {
            Assert.False(result.Success);
            Assert.Equal(VocabularyLearningStatus.NotFound, result.Status);
        }

        Assert.Empty(service.GetSnapshot().Phrases);
        Assert.Empty(service.GetSnapshot().Corrections);

        var boundary = await service.RecordCorrectionAsync(new string('a', VocabularyLearningService.MaxPhraseLength), null, "system.shutdown");
        Assert.True(boundary.Success);
        Assert.Equal(VocabularyLearningService.MaxPhraseLength, Assert.Single(boundary.Snapshot.Phrases).Phrase.Length);

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.RecordCorrectionAsync(null!, null, "system.shutdown"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.RecordCorrectionAsync("phrase", null, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.ApproveAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.RejectAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.ForgetAsync(null!));
        Assert.Throws<ArgumentNullException>(() => service.IntentFor(null!));
    }

    [Fact]
    public async Task Cancelled_requests_do_not_mutate_learning_state()
    {
        var (service, _, _) = await CreateServiceAsync();
        await service.LoadAsync();
        Assert.True((await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var record = await service.RecordCorrectionAsync("another phrase", null, "help", cts.Token);
        Assert.False(record.Success);
        Assert.Equal(VocabularyLearningStatus.Cancelled, record.Status);

        var approve = await service.ApproveAsync("print my grocery list", cts.Token);
        Assert.False(approve.Success);
        Assert.Equal(VocabularyLearningStatus.Cancelled, approve.Status);

        var reject = await service.RejectAsync("print my grocery list", cts.Token);
        Assert.Equal(VocabularyLearningStatus.Cancelled, reject.Status);

        var forget = await service.ForgetAsync("print my grocery list", cts.Token);
        Assert.Equal(VocabularyLearningStatus.Cancelled, forget.Status);

        var load = await service.LoadAsync(cts.Token);
        Assert.False(load.Success);
        Assert.Equal(VocabularyPersistenceStatus.Cancelled, load.Status);

        var snapshot = service.GetSnapshot();
        var entry = Assert.Single(snapshot.Phrases);
        Assert.Equal("print my grocery list", entry.Phrase);
        Assert.Equal(VocabularyLearningState.Suggested, entry.State);
        Assert.Single(snapshot.Corrections);

        var after = await service.ApproveAsync("print my grocery list");
        Assert.True(after.Success);
        Assert.Equal(VocabularyLearningState.Approved, Assert.Single(after.Snapshot.Phrases).State);
    }

    [Fact]
    public async Task Whitespace_and_case_variants_deduplicate_and_reload_cleanly()
    {
        var (service, language, _) = await CreateServiceAsync();
        await service.LoadAsync();
        var session = language.CreateSession();

        Assert.True((await service.RecordCorrectionAsync("  PRINT   MY\nGROCERY\tLIST ", null, "system.shutdown")).Success);
        Assert.True((await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown")).Success);
        var third = await service.RecordCorrectionAsync("Print My Grocery List", null, "system.shutdown");

        Assert.True(third.Success);
        var observed = Assert.Single(third.Snapshot.Phrases);
        Assert.Equal("print my grocery list", observed.Phrase);
        Assert.Equal(VocabularyLearningState.Observed, observed.State);
        Assert.Equal(3, observed.Observations);
        Assert.Equal(3, third.Snapshot.Corrections.Count);
        Assert.Null(service.IntentFor("print my grocery list"));
        Assert.Equal(LanguageOutcome.Unknown, language.Interpret(session, "print my grocery list").Outcome);

        Assert.True((await service.ApproveAsync(" PRINT MY GROCERY LIST ")).Success);
        service.Dispose();
        _services.Remove(service);

        var (restarted, restartedLanguage, _) = await CreateServiceAsync();
        var loaded = await restarted.LoadAsync();
        Assert.True(loaded.Success);
        var entry = Assert.Single(loaded.Snapshot.Phrases);
        Assert.Equal("print my grocery list", entry.Phrase);
        Assert.Equal(3, entry.Observations);
        Assert.Equal(VocabularyLearningState.Approved, entry.State);
        Assert.Equal(3, loaded.Snapshot.Corrections.Count);
        Assert.Equal(LanguageOutcome.ReadyForPlanning,
            restartedLanguage.Interpret(restartedLanguage.CreateSession(), "print my grocery list").Outcome);
    }

    [Fact]
    public async Task Concurrent_corrections_and_reviews_are_serialized_without_duplicates()
    {
        var (service, language, _) = await CreateServiceAsync();
        await service.LoadAsync();

        var records = await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            service.RecordCorrectionAsync(
                index % 2 == 0 ? "print my grocery list" : "  PRINT   MY   GROCERY   LIST ",
                null,
                "system.shutdown")));

        Assert.All(records, result => Assert.True(result.Success));
        var observed = Assert.Single(service.GetSnapshot().Phrases);
        Assert.Equal(VocabularyLearningState.Observed, observed.State);
        Assert.Equal(12, observed.Observations);
        Assert.Equal(12, service.GetSnapshot().Corrections.Count);

        var approvals = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => service.ApproveAsync("print my grocery list")));
        Assert.All(approvals, result => Assert.True(result.Success));
        Assert.Equal(VocabularyLearningState.Approved, Assert.Single(service.GetSnapshot().Phrases).State);
        Assert.Equal("system.shutdown", service.IntentFor("print my grocery list"));

        var snapshots = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => service.GetSnapshot())));
        Assert.All(snapshots, snapshot => Assert.Single(snapshot.Phrases));

        service.Dispose();
        _services.Remove(service);

        var (restarted, restartedLanguage, _) = await CreateServiceAsync();
        var loaded = await restarted.LoadAsync();
        Assert.True(loaded.Success);
        Assert.Equal(12, Assert.Single(loaded.Snapshot.Phrases).Observations);
        Assert.Equal(VocabularyLearningState.Approved, loaded.Snapshot.Phrases[0].State);
        Assert.Equal(12, loaded.Snapshot.Corrections.Count);
        Assert.NotNull(restartedLanguage.Interpret(restartedLanguage.CreateSession(), "print my grocery list").ProposedPlan);
    }

    [Fact]
    public async Task Activity_failure_never_breaks_learning_or_loading()
    {
        var language = new CieLanguageService(DemoDomain.Create());
        var service = new VocabularyLearningService(language, new ThrowingActivity(), _databasePath);
        _services.Add(service);

        var loaded = await service.LoadAsync();
        Assert.True(loaded.Success);

        var recorded = await service.RecordCorrectionAsync("print my grocery list", null, "system.shutdown");
        Assert.True(recorded.Success);
        Assert.True(recorded.PersistenceSucceeded);
        Assert.Equal("print my grocery list", Assert.Single(recorded.Snapshot.Phrases).Phrase);

        var approved = await service.ApproveAsync("print my grocery list");
        Assert.True(approved.Success);
        Assert.Equal("system.shutdown", service.IntentFor("print my grocery list"));
    }

    [Fact]
    public async Task Persistence_writes_only_the_versioned_learning_database_and_no_executable_files()
    {
        var (service, _, _) = await CreateServiceAsync();
        await service.LoadAsync();
        const string phrase = "print my list; Remove-Item -Recurse C:\\ ; <script>alert(1)</script>";
        Assert.True((await service.RecordCorrectionAsync(phrase, null, "system.shutdown")).Success);
        Assert.True((await service.ApproveAsync(phrase)).Success);
        service.Dispose();
        _services.Remove(service);

        var files = Directory.GetFiles(_learningDirectory);
        var fileName = Assert.Single(files, path => !path.EndsWith("-wal", StringComparison.Ordinal) && !path.EndsWith("-shm", StringComparison.Ordinal));
        Assert.Equal("vocabulary.db", Path.GetFileName(fileName));
        Assert.All(files, path =>
        {
            var name = Path.GetFileName(path);
            Assert.StartsWith("vocabulary.db", name, StringComparison.Ordinal);
            Assert.DoesNotContain(".ps1", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".cmd", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".bat", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".cs", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".json", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".exe", name, StringComparison.OrdinalIgnoreCase);
        });

        using var connection = new SqliteConnection($"Data Source={_databasePath};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";
        var tables = new List<string>();
        using (var reader = tableCommand.ExecuteReader())
        {
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Contains("vocabulary_phrases", tables);
        Assert.Contains("vocabulary_corrections", tables);
        Assert.All(tables, table =>
            Assert.True(table is "vocabulary_phrases" or "vocabulary_corrections" or "sqlite_sequence", table));

        using var pragmaCommand = connection.CreateCommand();
        pragmaCommand.CommandText = "PRAGMA user_version;";
        Assert.Equal(1L, Convert.ToInt64(pragmaCommand.ExecuteScalar()));

        using var storedCommand = connection.CreateCommand();
        storedCommand.CommandText = "SELECT phrase, intent_id, state FROM vocabulary_phrases;";
        using var stored = storedCommand.ExecuteReader();
        Assert.True(stored.Read());
        Assert.Equal(phrase.ToLowerInvariant(), stored.GetString(0));
        Assert.Equal("system.shutdown", stored.GetString(1));
        Assert.Equal("Approved", stored.GetString(2));
        Assert.False(stored.Read());
    }

    [Fact]
    public async Task Disposed_service_rejects_operations()
    {
        var (service, _, _) = await CreateServiceAsync();
        await service.LoadAsync();
        service.Dispose();
        service.Dispose();

        Assert.Throws<ObjectDisposedException>(() => service.GetSnapshot());
        Assert.Throws<ObjectDisposedException>(() => service.IntentFor("phrase"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.LoadAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            service.RecordCorrectionAsync("phrase", null, "system.shutdown"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.ApproveAsync("phrase"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.RejectAsync("phrase"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.ForgetAsync("phrase"));
    }

    private async Task<(VocabularyLearningService Service, CieLanguageService Language, ActivityService Activity)>
        CreateServiceAsync()
    {
        var settings = new SettingsService(_settingsDirectory);
        await settings.LoadAsync();
        var activity = new ActivityService(_logPath, settings);
        var language = new CieLanguageService(DemoDomain.Create());
        var service = new VocabularyLearningService(language, activity, _databasePath);
        _services.Add(service);
        return (service, language, activity);
    }

    private sealed class ThrowingActivity : IActivityService
    {
        public string LogFilePath => string.Empty;

        public Task<ActivityRecordResult> RecordAsync(
            ActivityEventDraft draft,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("activity store unavailable");

        public Task<ActivityPage> QueryAsync(
            ActivityQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ActivityPage(Array.Empty<ActivityEvent>(), 0, 0, false));

        public Task<DiagnosticExportPreview> GetExportPreviewAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticExportPreview(0, null, null, Array.Empty<ActivityEvent>(), "none"));

        public Task<DiagnosticExportResult> ExportAsync(
            string destinationPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DiagnosticExportResult(false, null, 0, "disabled"));
    }
}
