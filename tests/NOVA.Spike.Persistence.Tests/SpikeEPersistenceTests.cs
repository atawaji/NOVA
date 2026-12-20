using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Xunit;

namespace NOVA.Spike.Persistence.Tests;

public sealed class SpikeEPersistenceTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Open_FreshDatabase_AppliesMigrationsAndEnablesWal()
    {
        using var workspace = new TempWorkspace();
        using var database = SqliteDatabase.Open(workspace.FilePath("fresh.db"));

        Assert.Equal(SqliteDatabase.CurrentSchemaVersion, database.SchemaVersion);
        Assert.Equal("wal", database.JournalMode, ignoreCase: true);
        Assert.NotEmpty(database.SqliteVersion);
        Assert.Equal(2, CountObjects(database, "table", "notes") + CountObjects(database, "table", "audit_events"));
        Assert.Equal(0, new NoteRepository(database).Count());
    }

    [Fact]
    public void Open_ExistingDatabase_IsIdempotentAndPreservesData()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.FilePath("existing.db");
        long noteId;
        using (var first = SqliteDatabase.Open(path))
        {
            noteId = new NoteRepository(first).Add("Persisted note", "Body", timestampUtc: FixedTime).Id;
        }

        using var reopened = SqliteDatabase.Open(path);

        Assert.Equal(SqliteDatabase.CurrentSchemaVersion, reopened.SchemaVersion);
        var note = Assert.IsType<NoteRecord>(new NoteRepository(reopened).Get(noteId));
        Assert.Equal("Persisted note", note.Title);
        Assert.Equal(FixedTime, note.CreatedUtc);
    }

    [Fact]
    public void Open_FutureSchema_ThrowsWithoutModifyingTheFile()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.FilePath("future.db");
        CreateRawDatabase(path, 99);
        var hashBefore = HashFile(path);

        var exception = Assert.Throws<SchemaVersionException>(() => SqliteDatabase.Open(path));

        Assert.Equal(99, exception.DatabaseVersion);
        Assert.Equal(SqliteDatabase.CurrentSchemaVersion, exception.SupportedVersion);
        Assert.Equal(hashBefore, HashFile(path));
    }

    [Fact]
    public void Open_NegativeSchemaVersion_IsRejected()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.FilePath("negative.db");
        CreateRawDatabase(path, -1);

        var exception = Assert.Throws<SchemaVersionException>(() => SqliteDatabase.Open(path));

        Assert.Equal(-1, exception.DatabaseVersion);
    }

    [Fact]
    public void Open_CorruptFile_ThrowsInvalidDataException()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.FilePath("corrupt.db");
        File.WriteAllText(path, "this is not a SQLite database");

        Assert.Throws<InvalidDataException>(() => SqliteDatabase.Open(path));
    }

    [Fact]
    public void Open_RejectsNonContiguousMigrationPlan()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.FilePath("bad-plan.db");
        var migrations = new[]
        {
            new Migration(2, "starts at two", static (_, _) => { }),
        };

        var exception = Assert.Throws<ArgumentException>(() => SqliteDatabase.Open(path, migrations));

        Assert.Contains("contiguous", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FailedMigration_RollsBackDdlAndPreservesExistingData()
    {
        using var workspace = new TempWorkspace();
        var path = workspace.FilePath("migration-failure.db");
        using (var initial = SqliteDatabase.Open(path, new[] { SqliteDatabase.DefaultMigrations[0] }))
        {
            new NoteRepository(initial).Add("Preserved note", "Existing data", timestampUtc: FixedTime);
        }

        var failing = new Migration(
            2,
            "failing migration",
            static (connection, transaction) =>
            {
                SqliteDatabase.ExecuteNonQuery(connection, transaction, "CREATE TABLE partial_probe (id INTEGER PRIMARY KEY);");
                SqliteDatabase.ExecuteNonQuery(connection, transaction, "INSERT INTO notes (title, body, pinned, created_utc, updated_utc) VALUES ('Partial', 'Must roll back', 0, '2026-12-20T12:00:00.0000000+00:00', '2026-12-20T12:00:00.0000000+00:00');");
                throw new InvalidOperationException("intentional migration failure");
            });
        var migrations = new[] { SqliteDatabase.DefaultMigrations[0], failing };

        var exception = Assert.Throws<InvalidOperationException>(() => SqliteDatabase.Open(path, migrations));

        Assert.Equal("intentional migration failure", exception.Message);
        using var verified = SqliteDatabase.Open(path, new[] { SqliteDatabase.DefaultMigrations[0] });
        Assert.Equal(1, verified.SchemaVersion);
        Assert.Equal(0, CountObjects(verified, "table", "partial_probe"));
        var repository = new NoteRepository(verified);
        Assert.Equal(1, repository.Count());
        Assert.Equal("Preserved note", repository.List()[0].Title);

        // Once a corrected migration is supplied, the upgrade succeeds and keeps the data.
        using var upgraded = SqliteDatabase.Open(path, SqliteDatabase.DefaultMigrations);
        Assert.Equal(2, upgraded.SchemaVersion);
        Assert.Equal(1, new NoteRepository(upgraded).Count());
        Assert.Equal(1, CountObjects(upgraded, "table", "audit_events"));
    }

    [Fact]
    public void RunInTransaction_RollsBackOnExceptionAndCommitsOnSuccess()
    {
        using var workspace = new TempWorkspace();
        using var database = SqliteDatabase.Open(workspace.FilePath("transactions.db"));
        var repository = new NoteRepository(database);

        Assert.Throws<InvalidOperationException>(() => database.RunInTransaction<int>((_, transaction) =>
        {
            repository.Add("Rolled back", "Must not persist", transaction: transaction);
            throw new InvalidOperationException("rollback probe");
        }));

        Assert.Equal(0, repository.Count());
        Assert.Empty(repository.Search("Rolled back"));

        database.RunInTransaction((_, transaction) =>
        {
            repository.Add("Committed A", "Body A", transaction: transaction);
            repository.Add("Committed B", "Body B", transaction: transaction);
            return 0;
        });

        Assert.Equal(2, repository.Count());
    }

    [Fact]
    public void Repository_RoundTripsTypedValuesAndCrudOperations()
    {
        using var workspace = new TempWorkspace();
        using var database = SqliteDatabase.Open(workspace.FilePath("repository.db"));
        var repository = new NoteRepository(database);

        var inserted = repository.Add("Title", "Body", pinned: true, timestampUtc: FixedTime);
        var fetched = Assert.IsType<NoteRecord>(repository.Get(inserted.Id));
        Assert.True(fetched.Pinned);
        Assert.Equal(FixedTime, fetched.CreatedUtc);
        Assert.Equal(FixedTime, fetched.UpdatedUtc);

        var later = FixedTime.AddMinutes(5);
        Assert.True(repository.Update(inserted.Id, "Updated title", "Updated body", pinned: false, timestampUtc: later));
        var updated = Assert.IsType<NoteRecord>(repository.Get(inserted.Id));
        Assert.Equal("Updated title", updated.Title);
        Assert.Equal("Updated body", updated.Body);
        Assert.False(updated.Pinned);
        Assert.Equal(FixedTime, updated.CreatedUtc);
        Assert.Equal(later, updated.UpdatedUtc);

        Assert.False(repository.Update(9999, "Missing", "Missing", pinned: false));
        Assert.True(repository.Delete(inserted.Id));
        Assert.False(repository.Delete(inserted.Id));
        Assert.Null(repository.Get(inserted.Id));
        Assert.Equal(0, repository.Count());
    }

    [Fact]
    public void Repository_List_OrdersNewestFirstAndAppliesLimitAndOffset()
    {
        using var workspace = new TempWorkspace();
        using var database = SqliteDatabase.Open(workspace.FilePath("list.db"));
        var repository = new NoteRepository(database);
        var first = repository.Add("One", "Body");
        var second = repository.Add("Two", "Body");
        var third = repository.Add("Three", "Body");

        var page = repository.List(limit: 2, offset: 1);

        Assert.Equal(new[] { second.Id, first.Id }, page.Select(n => n.Id));
        Assert.Equal(new[] { third.Id, second.Id, first.Id }, repository.List().Select(n => n.Id));
        Assert.Throws<ArgumentOutOfRangeException>(() => repository.List(limit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => repository.List(offset: -1));
    }

    [Fact]
    public void Repository_RejectsInvalidTitleAndBody()
    {
        using var workspace = new TempWorkspace();
        using var database = SqliteDatabase.Open(workspace.FilePath("validation.db"));
        var repository = new NoteRepository(database);

        Assert.Throws<ArgumentException>(() => repository.Add(string.Empty, "Body"));
        Assert.Throws<ArgumentException>(() => repository.Add(new string('t', 101), "Body"));
        Assert.Throws<ArgumentException>(() => repository.Add("Title", new string('b', 2001)));
        Assert.Throws<ArgumentNullException>(() => repository.Add(null!, "Body"));
    }

    [Fact]
    public void Repository_ParameterizedSearch_TreatsSqlAndWildcardsLiterally()
    {
        using var workspace = new TempWorkspace();
        using var database = SqliteDatabase.Open(workspace.FilePath("search.db"));
        var repository = new NoteRepository(database);
        var injected = repository.Add("Injection", "'; DROP TABLE notes;--", timestampUtc: FixedTime);
        repository.Add("100% coverage", "foo_bar", timestampUtc: FixedTime);

        var injectionResults = repository.Search("'; DROP TABLE notes;--");
        var percentResults = repository.Search("%");
        var underscoreResults = repository.Search("_");

        Assert.Equal(injected.Id, Assert.Single(injectionResults).Id);
        Assert.Equal("100% coverage", Assert.Single(percentResults).Title);
        Assert.Equal("100% coverage", Assert.Single(underscoreResults).Title);
        Assert.Equal(2, repository.Count());
        Assert.Empty(repository.Search("   "));
    }

    [Fact]
    public void BackupAndRestore_ProducesVerifiedSnapshotWithoutLaterMutations()
    {
        using var workspace = new TempWorkspace();
        var livePath = workspace.FilePath("live.db");
        var backupPath = workspace.FilePath("backups/snapshot.db");
        var restorePath = workspace.FilePath("restore/restored.db");
        using var live = SqliteDatabase.Open(livePath);
        var liveRepository = new NoteRepository(live);
        var first = liveRepository.Add("Snapshot A", "Before backup", pinned: true, timestampUtc: FixedTime);
        liveRepository.Add("Snapshot B", "Before backup", timestampUtc: FixedTime);

        var created = SqliteBackup.Create(live, backupPath);
        liveRepository.Add("After backup", "Must not appear in snapshot");
        var restored = SqliteBackup.Restore(backupPath, restorePath);

        Assert.Equal(2, created.NoteCount);
        Assert.Equal(SqliteDatabase.CurrentSchemaVersion, created.SchemaVersion);
        Assert.Equal("ok", created.IntegrityCheck, ignoreCase: true);
        Assert.Equal(2, restored.NoteCount);
        using var restoredDatabase = SqliteDatabase.Open(restorePath);
        var restoredRepository = new NoteRepository(restoredDatabase);
        Assert.Equal(2, restoredRepository.Count());
        Assert.True(restoredRepository.Get(first.Id)?.Pinned);
        Assert.Empty(restoredRepository.Search("After backup"));
    }

    [Fact]
    public void Restore_ReplacesExistingDestinationWithBackupSnapshot()
    {
        using var workspace = new TempWorkspace();
        var livePath = workspace.FilePath("live.db");
        var backupPath = workspace.FilePath("backup.db");
        var destinationPath = workspace.FilePath("destination.db");
        using (var live = SqliteDatabase.Open(livePath))
        {
            new NoteRepository(live).Add("Backup note", "Backup body");
            SqliteBackup.Create(live, backupPath);
        }
        using (var destination = SqliteDatabase.Open(destinationPath))
        {
            new NoteRepository(destination).Add("Sentinel note", "Must be replaced");
        }

        SqliteBackup.Restore(backupPath, destinationPath);

        using var restored = SqliteDatabase.Open(destinationPath);
        var repository = new NoteRepository(restored);
        Assert.Equal(1, repository.Count());
        Assert.Equal("Backup note", repository.List()[0].Title);
    }

    [Fact]
    public void Restore_CorruptBackup_ThrowsAndLeavesDestinationUnchanged()
    {
        using var workspace = new TempWorkspace();
        var corruptPath = workspace.FilePath("corrupt.backup");
        File.WriteAllText(corruptPath, "definitely not a SQLite file");
        var destinationPath = workspace.FilePath("destination.db");
        using (var destination = SqliteDatabase.Open(destinationPath))
        {
            new NoteRepository(destination).Add("Sentinel note", "Must survive rejected restore");
        }
        var hashBefore = HashFile(destinationPath);

        Assert.Throws<InvalidDataException>(() => SqliteBackup.Verify(corruptPath));
        Assert.Throws<InvalidDataException>(() => SqliteBackup.Restore(corruptPath, destinationPath));

        Assert.Equal(hashBefore, HashFile(destinationPath));
        using var verified = SqliteDatabase.Open(destinationPath);
        var repository = new NoteRepository(verified);
        Assert.Equal(1, repository.Count());
        Assert.Equal("Sentinel note", repository.List()[0].Title);
    }

    [Fact]
    public void Restore_FutureSchemaBackup_ThrowsAndLeavesDestinationUnchanged()
    {
        using var workspace = new TempWorkspace();
        var futurePath = workspace.FilePath("future.backup");
        CreateRawDatabase(futurePath, 99);
        var destinationPath = workspace.FilePath("destination.db");
        using (var destination = SqliteDatabase.Open(destinationPath))
        {
            new NoteRepository(destination).Add("Sentinel note", "Must survive rejected restore");
        }
        var hashBefore = HashFile(destinationPath);

        var exception = Assert.Throws<SchemaVersionException>(() => SqliteBackup.Restore(futurePath, destinationPath));

        Assert.Equal(99, exception.DatabaseVersion);
        Assert.Equal(hashBefore, HashFile(destinationPath));
        using var verified = SqliteDatabase.Open(destinationPath);
        Assert.Equal("Sentinel note", new NoteRepository(verified).List()[0].Title);
    }

    [Fact]
    public void BackupAndRestore_RejectLiveOrSamePaths()
    {
        using var workspace = new TempWorkspace();
        var livePath = workspace.FilePath("live.db");
        var backupPath = workspace.FilePath("backup.db");
        using var live = SqliteDatabase.Open(livePath);

        Assert.Throws<InvalidOperationException>(() => SqliteBackup.Create(live, livePath));
        SqliteBackup.Create(live, backupPath);
        Assert.Throws<InvalidOperationException>(() => SqliteBackup.Restore(backupPath, backupPath));
    }

    [Fact]
    public async Task ConcurrentWriters_OnIndependentConnections_DoNotLoseRows()
    {
        using var workspace = new TempWorkspace();
        var databasePath = workspace.FilePath("concurrent.db");
        using var live = SqliteDatabase.Open(databasePath);
        var repository = new NoteRepository(live);
        const int workers = 3;
        const int insertsPerWorker = 5;

        var tasks = Enumerable.Range(0, workers)
            .Select(worker => Task.Run(() =>
            {
                using var connection = SqliteDatabase.Open(databasePath);
                var workerRepository = new NoteRepository(connection);
                for (var index = 0; index < insertsPerWorker; index++)
                {
                    workerRepository.Add($"Worker {worker} item {index}", "Concurrent body");
                }
            }))
            .ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(workers * insertsPerWorker, repository.Count());
        Assert.Equal(workers, repository.Search("Worker").Select(n => n.Title.Split(' ')[1]).Distinct().Count());
    }

    private static void CreateRawDatabase(string path, long schemaVersion)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var connection = new SqliteConnection(SqliteDatabase.BuildConnectionString(path, SqliteOpenMode.ReadWriteCreate));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, body TEXT NOT NULL, pinned INTEGER NOT NULL DEFAULT 0, created_utc TEXT NOT NULL, updated_utc TEXT NOT NULL); PRAGMA user_version = {schemaVersion};";
        command.ExecuteNonQuery();
    }

    private static long CountObjects(SqliteDatabase database, string type, string name)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = @type AND name = @name;";
        command.Parameters.AddWithValue("@type", type);
        command.Parameters.AddWithValue("@name", name);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private sealed class TempWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "nova-spike-e-tests-" + Guid.NewGuid().ToString("N"));

        public TempWorkspace()
        {
            Directory.CreateDirectory(_root);
        }

        public string FilePath(string relative)
        {
            var full = System.IO.Path.Combine(_root, relative);
            var directory = System.IO.Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            return full;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                {
                    Directory.Delete(_root, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup of the isolated test workspace.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort cleanup of the isolated test workspace.
            }
        }
    }
}
