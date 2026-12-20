using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace NOVA.Spike.Persistence;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nova-spike-e-" + Guid.NewGuid().ToString("N"));
        try
        {
            var reportPath = Path.GetFullPath(GetOption(args, "--report")
                ?? Path.Combine(FindRepoRoot(), "artifacts", "phase0", "spike-e-report.json"));
            Directory.CreateDirectory(tempRoot);

            var databasePath = Path.Combine(tempRoot, "live", "nova-spike-e.db");
            var migrationPath = Path.Combine(tempRoot, "migration", "migration.db");
            var futurePath = Path.Combine(tempRoot, "future", "future.db");
            var backupPath = Path.Combine(tempRoot, "backup", "nova-spike-e.backup.db");
            var corruptPath = Path.Combine(tempRoot, "backup", "corrupt.backup.db");
            var restorePath = Path.Combine(tempRoot, "restore", "restored.db");

            var measurements = new Dictionary<string, object?>();
            var checks = new Dictionary<string, object?>();

            using var live = SqliteDatabase.Open(databasePath);
            var repository = new NoteRepository(live);
            checks["freshDatabaseSchemaVersion"] = live.SchemaVersion;
            checks["sqliteVersion"] = live.SqliteVersion;
            checks["journalMode"] = live.JournalMode;
            Check(live.SchemaVersion == SqliteDatabase.CurrentSchemaVersion, "Fresh database did not reach the current schema version.");
            Check(string.Equals(live.JournalMode, "wal", StringComparison.OrdinalIgnoreCase), "WAL journal mode was not enabled.");

            // Repository CRUD and parameterized input.
            var first = repository.Add("First note", "Plain body", pinned: false, new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
            var second = repository.Add("100% coverage", "Discount text stays literal", pinned: false, new DateTimeOffset(2026, 12, 20, 12, 1, 0, TimeSpan.Zero));
            var updated = repository.Update(first.Id, "Updated first note", "Updated body", pinned: true, new DateTimeOffset(2026, 12, 20, 12, 2, 0, TimeSpan.Zero));
            var readBack = repository.Get(first.Id);
            var deleted = repository.Delete(second.Id);
            var injected = repository.Add("Injection text", "'; DROP TABLE notes;--", pinned: false, new DateTimeOffset(2026, 12, 20, 12, 3, 0, TimeSpan.Zero));
            var injectionSearch = repository.Search("'; DROP TABLE notes;--");
            var tableSurvived = repository.Count() == 2;
            Check(updated && readBack is not null && readBack.Pinned && readBack.Title == "Updated first note", "Repository update/get failed.");
            Check(deleted && repository.Get(second.Id) is null, "Repository delete failed.");
            Check(injectionSearch.Count == 1 && injectionSearch[0].Id == injected.Id && tableSurvived, "Parameterized search or SQL injection handling failed.");
            checks["repository"] = new Dictionary<string, object?>
            {
                ["inserted"] = 3,
                ["updated"] = updated,
                ["delete"] = deleted,
                ["readBackPinned"] = readBack?.Pinned,
                ["countAfterDelete"] = 1,
                ["sqlInjectionStoredLiterally"] = tableSurvived && injectionSearch.Count == 1,
            };
            var wildcardNote = repository.Add("100% literal_match", "Wildcard characters stay literal", pinned: false, new DateTimeOffset(2026, 12, 20, 12, 4, 0, TimeSpan.Zero));
            var percentSearch = repository.Search("%");
            var underscoreSearch = repository.Search("_");
            var wildcardEscaped = percentSearch.Count == 1 && percentSearch[0].Id == wildcardNote.Id
                && underscoreSearch.Count == 1 && underscoreSearch[0].Id == wildcardNote.Id;
            Check(wildcardEscaped, "LIKE wildcard characters were not escaped.");
            checks["wildcardEscaping"] = wildcardEscaped;

            // Transaction rollback and commit.
            var countBeforeRollback = repository.Count();
            var rollbackObserved = false;
            try
            {
                live.RunInTransaction<int>((_, transaction) =>
                {
                    repository.Add("Rolled back note", "Must not persist", transaction: transaction);
                    throw new InvalidOperationException("intentional rollback probe");
                });
            }
            catch (InvalidOperationException ex) when (ex.Message == "intentional rollback probe")
            {
                rollbackObserved = true;
            }
            var rollbackRemoved = repository.Count() == countBeforeRollback && repository.Search("Rolled back note").Count == 0;
            live.RunInTransaction((_, transaction) =>
            {
                repository.Add("Committed one", "First committed note", transaction: transaction);
                repository.Add("Committed two", "Second committed note", transaction: transaction);
                return 0;
            });
            var committed = repository.Count() == countBeforeRollback + 2;
            Check(rollbackObserved && rollbackRemoved && committed, "Transaction rollback or commit failed.");
            checks["transactions"] = new Dictionary<string, object?>
            {
                ["rollbackObserved"] = rollbackObserved,
                ["rollbackRemovedPartialWrite"] = rollbackRemoved,
                ["commitAddedBothRows"] = committed,
                ["countAfterCommit"] = repository.Count(),
            };

            // Migration failure must roll back DDL and preserve the prior schema/data.
            using (var initial = SqliteDatabase.Open(migrationPath, new[] { SqliteDatabase.DefaultMigrations[0] }))
            {
                new NoteRepository(initial).Add("Preserved note", "Exists before failed migration");
                Check(initial.SchemaVersion == 1, "Initial migration did not stop at version 1.");
            }
            var failingMigration = new Migration(
                2,
                "intentional failing migration",
                static (connection, transaction) =>
                {
                    SqliteDatabase.ExecuteNonQuery(connection, transaction, "CREATE TABLE partial_probe (id INTEGER PRIMARY KEY);");
                    throw new InvalidOperationException("intentional migration failure");
                });
            var migrationFailureObserved = false;
            try
            {
                using var failed = SqliteDatabase.Open(
                    migrationPath,
                    new[] { SqliteDatabase.DefaultMigrations[0], failingMigration });
            }
            catch (InvalidOperationException ex) when (ex.Message == "intentional migration failure")
            {
                migrationFailureObserved = true;
            }
            using (var afterFailure = SqliteDatabase.Open(migrationPath, new[] { SqliteDatabase.DefaultMigrations[0] }))
            {
                var partialTableCount = Convert.ToInt64(
                    Scalar(afterFailure, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'partial_probe';"),
                    CultureInfo.InvariantCulture);
                var migrationDataPreserved = new NoteRepository(afterFailure).Count() == 1;
                Check(migrationFailureObserved && afterFailure.SchemaVersion == 1 && partialTableCount == 0 && migrationDataPreserved,
                    "Failed migration was not fully rolled back.");
                checks["migrationFailure"] = new Dictionary<string, object?>
                {
                    ["failureObserved"] = migrationFailureObserved,
                    ["schemaVersionAfterRollback"] = afterFailure.SchemaVersion,
                    ["partialDdlRolledBack"] = partialTableCount == 0,
                    ["priorDataPreserved"] = migrationDataPreserved,
                };
            }

            // Existing database reopens idempotently without reapplying migrations.
            using (var reopened = SqliteDatabase.Open(databasePath))
            {
                Check(reopened.SchemaVersion == SqliteDatabase.CurrentSchemaVersion && new NoteRepository(reopened).Count() == repository.Count(),
                    "Reopening the database was not idempotent.");
                checks["reopenIdempotent"] = true;
            }

            // A future schema version is rejected before the file is modified.
            Directory.CreateDirectory(Path.GetDirectoryName(futurePath)!);
            using (var raw = new SqliteConnection(SqliteDatabase.BuildConnectionString(futurePath, SqliteOpenMode.ReadWriteCreate)))
            {
                raw.Open();
                using var setup = raw.CreateCommand();
                setup.CommandText = "CREATE TABLE future_table (id INTEGER PRIMARY KEY); PRAGMA user_version = 99;";
                setup.ExecuteNonQuery();
            }
            var futureRejected = false;
            var futureReportedVersion = 0L;
            try
            {
                using var rejected = SqliteDatabase.Open(futurePath);
            }
            catch (SchemaVersionException ex)
            {
                futureRejected = ex.DatabaseVersion == 99 && ex.SupportedVersion == SqliteDatabase.CurrentSchemaVersion;
                futureReportedVersion = ex.DatabaseVersion;
            }
            Check(futureRejected, "Future schema version was not rejected.");
            checks["schemaVersionRejection"] = new Dictionary<string, object?>
            {
                ["rejected"] = futureRejected,
                ["databaseVersion"] = futureReportedVersion,
                ["supportedVersion"] = SqliteDatabase.CurrentSchemaVersion,
            };

            // Online backup while live, verify, mutate after backup, then restore over an existing file.
            var backupStopwatch = Stopwatch.StartNew();
            var backupInfo = SqliteBackup.Create(live, backupPath);
            backupStopwatch.Stop();
            measurements["backupMs"] = Round(backupStopwatch.Elapsed.TotalMilliseconds);
            var snapshotCount = repository.Count();
            repository.Add("Post-backup mutation", "Must not be present in the backup");
            Check(backupInfo.SchemaVersion == SqliteDatabase.CurrentSchemaVersion && backupInfo.NoteCount == snapshotCount,
                "Backup metadata did not match the snapshot.");

            using (var sentinel = SqliteDatabase.Open(restorePath))
            {
                new NoteRepository(sentinel).Add("Sentinel note", "Existing destination data before restore");
            }
            using (var restored = SqliteDatabase.Open(restorePath))
            {
                Check(new NoteRepository(restored).Count() == 1, "Restore destination setup failed.");
            }

            var corruptBytes = "this is not a SQLite database"u8.ToArray();
            File.WriteAllBytes(corruptPath, corruptBytes);
            var corruptRejected = false;
            try
            {
                SqliteBackup.Verify(corruptPath);
            }
            catch (InvalidDataException)
            {
                corruptRejected = true;
            }
            var corruptRestoreRejected = false;
            try
            {
                SqliteBackup.Restore(corruptPath, restorePath);
            }
            catch (InvalidDataException)
            {
                corruptRestoreRejected = true;
            }
            Check(corruptRejected && corruptRestoreRejected, "Corrupt backup was not rejected.");
            using (var untouched = SqliteDatabase.Open(restorePath))
            {
                var sentinelRepo = new NoteRepository(untouched);
                var destinationUntouched = sentinelRepo.Count() == 1 && sentinelRepo.List()[0].Title == "Sentinel note";
                Check(destinationUntouched, "Rejected restore modified the destination.");
            }

            var futureBackupRejected = false;
            try
            {
                SqliteBackup.Restore(futurePath, restorePath);
            }
            catch (SchemaVersionException ex)
            {
                futureBackupRejected = ex.DatabaseVersion == 99;
            }
            Check(futureBackupRejected, "Future-schema restore was not rejected.");

            var restoreStopwatch = Stopwatch.StartNew();
            var restoreInfo = SqliteBackup.Restore(backupPath, restorePath);
            restoreStopwatch.Stop();
            measurements["restoreMs"] = Round(restoreStopwatch.Elapsed.TotalMilliseconds);
            using (var restored = SqliteDatabase.Open(restorePath))
            {
                var restoredRepo = new NoteRepository(restored);
                var restoredTitles = restoredRepo.List().Select(n => n.Title).OrderBy(t => t, StringComparer.Ordinal).ToArray();
                var restoreReplacedDestination = restoredRepo.Count() == snapshotCount
                    && !restoredTitles.Contains("Sentinel note", StringComparer.Ordinal)
                    && !restoredTitles.Contains("Post-backup mutation", StringComparer.Ordinal)
                    && restored.SchemaVersion == SqliteDatabase.CurrentSchemaVersion;
                Check(restoreReplacedDestination && restoreInfo.NoteCount == snapshotCount, "Restore did not reproduce the verified backup.");
                checks["backupRestore"] = new Dictionary<string, object?>
                {
                    ["backupSchemaVersion"] = backupInfo.SchemaVersion,
                    ["backupNoteCount"] = backupInfo.NoteCount,
                    ["backupIntegrity"] = backupInfo.IntegrityCheck,
                    ["corruptBackupRejected"] = corruptRejected,
                    ["corruptRestoreRejected"] = corruptRestoreRejected,
                    ["rejectedRestoreLeftDestinationUntouched"] = true,
                    ["futureSchemaRestoreRejected"] = futureBackupRejected,
                    ["restoredNoteCount"] = restoredRepo.Count(),
                    ["restoredTitles"] = restoredTitles,
                    ["restoreReplacedExistingDestination"] = restoreReplacedDestination,
                };
            }

            // Concurrent writers on independent connections with WAL + busy timeout.
            var concurrencyStopwatch = Stopwatch.StartNew();
            var countBeforeConcurrency = repository.Count();
            const int workers = 4;
            const int insertsPerWorker = 8;
            var tasks = Enumerable.Range(0, workers)
                .Select(worker => Task.Run(() =>
                {
                    using var connection = SqliteDatabase.Open(databasePath);
                    var workerRepository = new NoteRepository(connection);
                    for (var i = 0; i < insertsPerWorker; i++)
                    {
                        workerRepository.Add(
                            FormattableString.Invariant($"Concurrent {worker}-{i}"),
                            "Concurrent writer probe",
                            timestampUtc: new DateTimeOffset(2026, 12, 20, 12, 10, worker, i, TimeSpan.Zero));
                    }
                }))
                .ToArray();
            await Task.WhenAll(tasks).ConfigureAwait(false);
            concurrencyStopwatch.Stop();
            measurements["concurrencyMs"] = Round(concurrencyStopwatch.Elapsed.TotalMilliseconds);
            var concurrentInsertCount = repository.Count() - countBeforeConcurrency;
            Check(concurrentInsertCount == workers * insertsPerWorker, "Concurrent writers lost rows.");
            checks["concurrency"] = new Dictionary<string, object?>
            {
                ["workers"] = workers,
                ["insertsPerWorker"] = insertsPerWorker,
                ["rowsAdded"] = concurrentInsertCount,
                ["expectedRowsAdded"] = workers * insertsPerWorker,
            };

            var report = new Dictionary<string, object?>
            {
                ["spike"] = "E - SQLite persistence prototype",
                ["schemaVersion"] = 1,
                ["generatedUtc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["command"] = Environment.CommandLine,
                ["environment"] = new Dictionary<string, object?>
                {
                    ["dotnetRuntime"] = Environment.Version.ToString(),
                    ["osVersion"] = Environment.OSVersion.VersionString,
                    ["architecture"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                    ["sqliteVersion"] = live.SqliteVersion,
                    ["journalMode"] = live.JournalMode,
                },
                ["checks"] = checks,
                ["measurements"] = measurements,
                ["limitations"] = new[] 
                {
                    "Prototype covers a notes/audit schema, not final F27 user-data formats.",
                    "Restore requires the destination database to be closed; F27 must own lifecycle locking and conflict preview.",
                    "No encryption-at-rest or schema checksum is implemented in this spike.",
                },
                ["recommendation"] = "Use Microsoft.Data.Sqlite with WAL, busy timeout, transactional versioned migrations (PRAGMA user_version), parameterized repositories, online BackupDatabase snapshots and verified temp-file restore. Carry full user-data conflict preview and lifecycle locking into F27.",
            };

            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            }) + Environment.NewLine).ConfigureAwait(false);

            Console.WriteLine($"SQLite {live.SqliteVersion}; schema v{live.SchemaVersion}; journal={live.JournalMode}");
            Console.WriteLine($"Migrations/transactions/backup/restore/schema-rejection/concurrency: PASS");
            Console.WriteLine($"Backup notes: {backupInfo.NoteCount}; restored notes: {snapshotCount}; concurrent inserts: {concurrentInsertCount}");
            Console.WriteLine($"Report: {reportPath}");
            Console.WriteLine("SPIKE E PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SPIKE E FAIL: {ex}");
            return 1;
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static object Scalar(SqliteDatabase database, string sql)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() ?? throw new InvalidOperationException("Scalar query returned null.");
    }

    private static double Round(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "NOVA.sln")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate the NOVA repository root.");
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"Option {name} requires a value.");
                }
                return args[i + 1];
            }
        }
        return null;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of the temporary spike workspace.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of the temporary spike workspace.
        }
    }
}
