using System.Globalization;
using Microsoft.Data.Sqlite;

namespace NOVA.Spike.Persistence;

public sealed class SchemaVersionException : InvalidOperationException
{
    public SchemaVersionException(long databaseVersion, long supportedVersion)
        : base($"Database schema version {databaseVersion.ToString(CultureInfo.InvariantCulture)} is not supported; maximum supported version is {supportedVersion.ToString(CultureInfo.InvariantCulture)}.")
    {
        DatabaseVersion = databaseVersion;
        SupportedVersion = supportedVersion;
    }

    public long DatabaseVersion { get; }

    public long SupportedVersion { get; }
}

public sealed record Migration(long Version, string Description, Action<SqliteConnection, SqliteTransaction> Apply);

public sealed record NoteRecord(
    long Id,
    string Title,
    string Body,
    bool Pinned,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public sealed record BackupInfo(long SchemaVersion, int NoteCount, string IntegrityCheck);

public sealed class SqliteDatabase : IDisposable
{
    public const long CurrentSchemaVersion = 2;

    private readonly SqliteConnection _connection;
    private bool _disposed;

    private SqliteDatabase(string databasePath, SqliteConnection connection, IReadOnlyList<Migration> migrations)
    {
        DatabasePath = databasePath;
        _connection = connection;
        Migrations = migrations;
    }

    public string DatabasePath { get; }

    public IReadOnlyList<Migration> Migrations { get; }

    internal SqliteConnection Connection
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _connection;
        }
    }

    public static IReadOnlyList<Migration> DefaultMigrations { get; } = new Migration[]
    {
        new(
            1,
            "create notes table",
            static (connection, transaction) =>
            {
                ExecuteNonQuery(
                    connection,
                    transaction,
                    """
                    CREATE TABLE notes (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        title TEXT NOT NULL CHECK (length(title) BETWEEN 1 AND 100),
                        body TEXT NOT NULL CHECK (length(body) <= 2000),
                        pinned INTEGER NOT NULL DEFAULT 0 CHECK (pinned IN (0, 1)),
                        created_utc TEXT NOT NULL,
                        updated_utc TEXT NOT NULL
                    );
                    CREATE INDEX ix_notes_created_utc ON notes (created_utc);
                    """);
            }),
        new(
            2,
            "create audit_events table",
            static (connection, transaction) =>
            {
                ExecuteNonQuery(
                    connection,
                    transaction,
                    """
                    CREATE TABLE audit_events (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        correlation_id TEXT NOT NULL CHECK (length(correlation_id) BETWEEN 1 AND 64),
                        action TEXT NOT NULL CHECK (length(action) BETWEEN 1 AND 80),
                        outcome TEXT NOT NULL CHECK (length(outcome) BETWEEN 1 AND 40),
                        reason_code TEXT NULL CHECK (reason_code IS NULL OR length(reason_code) <= 120),
                        occurred_utc TEXT NOT NULL
                    );
                    CREATE INDEX ix_audit_events_correlation_id ON audit_events (correlation_id);
                    CREATE INDEX ix_audit_events_occurred_utc ON audit_events (occurred_utc);
                    """);
            }),
    };

    public static SqliteDatabase Open(string databasePath, IReadOnlyList<Migration>? migrations = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("A database path is required.", nameof(databasePath));
        }

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var plan = BuildMigrationPlan(migrations ?? DefaultMigrations);
        var targetVersion = plan[^1].Version;
        var connection = new SqliteConnection(BuildConnectionString(fullPath, SqliteOpenMode.ReadWriteCreate));
        try
        {
            connection.Open();
            var databaseVersion = GetUserVersion(connection, transaction: null);
            if (databaseVersion < 0 || databaseVersion > targetVersion)
            {
                throw new SchemaVersionException(databaseVersion, targetVersion);
            }

            ConfigureConnection(connection);
            ApplyPendingMigrations(connection, plan, databaseVersion);
            return new SqliteDatabase(fullPath, connection, plan);
        }
        catch (SqliteException ex)
        {
            connection.Dispose();
            throw new InvalidDataException("The database file is corrupt, unreadable or not a SQLite database.", ex);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public long SchemaVersion => GetUserVersion(Connection, transaction: null);

    public string JournalMode
    {
        get
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";
            return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    public string SqliteVersion
    {
        get
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT sqlite_version();";
            return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    public T RunInTransaction<T>(Func<SqliteConnection, SqliteTransaction, T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        using var transaction = Connection.BeginTransaction();
        try
        {
            var result = action(Connection, transaction);
            transaction.Commit();
            return result;
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch (InvalidOperationException)
            {
                // SQLite may already have rolled back after a statement-level failure.
            }
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _connection.Dispose();
    }

    internal static string BuildConnectionString(string databasePath, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString();

    internal static long GetUserVersion(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version;";
        var scalar = command.ExecuteScalar();
        return scalar is null ? 0L : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    internal static void SetUserVersion(SqliteConnection connection, SqliteTransaction transaction, long version)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA user_version = {version.ToString(CultureInfo.InvariantCulture)};";
        command.ExecuteNonQuery();
    }

    internal static void ExecuteNonQuery(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void ConfigureConnection(SqliteConnection connection)
    {
        ExecuteNonQuery(
            connection,
            transaction: null,
            "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL;");
        using var journalCommand = connection.CreateCommand();
        journalCommand.CommandText = "PRAGMA journal_mode = WAL;";
        journalCommand.ExecuteScalar();
    }

    private static IReadOnlyList<Migration> BuildMigrationPlan(IReadOnlyList<Migration> migrations)
    {
        if (migrations.Count == 0)
        {
            throw new ArgumentException("At least one migration is required.", nameof(migrations));
        }

        var ordered = migrations.OrderBy(m => m.Version).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            var expected = index + 1L;
            var migration = ordered[index];
            if (migration.Version != expected)
            {
                throw new ArgumentException($"Migration versions must be contiguous from 1; expected {expected.ToString(CultureInfo.InvariantCulture)} but found {migration.Version.ToString(CultureInfo.InvariantCulture)}.", nameof(migrations));
            }
            if (string.IsNullOrWhiteSpace(migration.Description))
            {
                throw new ArgumentException("Every migration requires a description.", nameof(migrations));
            }
        }
        return ordered;
    }

    private static void ApplyPendingMigrations(SqliteConnection connection, IReadOnlyList<Migration> migrations, long currentVersion)
    {
        var pending = migrations.Where(m => m.Version > currentVersion).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        using var transaction = connection.BeginTransaction();
        try
        {
            foreach (var migration in pending)
            {
                migration.Apply(connection, transaction);
                SetUserVersion(connection, transaction, migration.Version);
            }
            transaction.Commit();
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch (InvalidOperationException)
            {
                // SQLite may already have rolled back after a statement-level failure.
            }
            throw;
        }
    }
}

public sealed class NoteRepository
{
    private readonly SqliteDatabase _database;

    public NoteRepository(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    public NoteRecord Add(
        string title,
        string body,
        bool pinned = false,
        DateTimeOffset? timestampUtc = null,
        SqliteTransaction? transaction = null)
    {
        Validate(title, body);
        var now = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        using var command = _database.Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO notes (title, body, pinned, created_utc, updated_utc)
            VALUES (@title, @body, @pinned, @created, @updated);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@title", title);
        command.Parameters.AddWithValue("@body", body);
        command.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        command.Parameters.AddWithValue("@created", now.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", now.ToString("O", CultureInfo.InvariantCulture));
        var id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        return new NoteRecord(id, title, body, pinned, now, now);
    }

    public NoteRecord? Get(long id)
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, title, body, pinned, created_utc, updated_utc
            FROM notes
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRecord(reader) : null;
    }

    public IReadOnlyList<NoteRecord> List(int limit = 100, int offset = 0)
    {
        if (limit is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 1000.");
        }
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Offset cannot be negative.");
        }

        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, title, body, pinned, created_utc, updated_utc
            FROM notes
            ORDER BY id DESC
            LIMIT @limit OFFSET @offset;
            """;
        command.Parameters.AddWithValue("@limit", limit);
        command.Parameters.AddWithValue("@offset", offset);
        using var reader = command.ExecuteReader();
        var records = new List<NoteRecord>();
        while (reader.Read())
        {
            records.Add(ReadRecord(reader));
        }
        return records;
    }

    public IReadOnlyList<NoteRecord> Search(string query, int limit = 100)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<NoteRecord>();
        }
        if (limit is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 1000.");
        }

        var escaped = query
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, title, body, pinned, created_utc, updated_utc
            FROM notes
            WHERE title LIKE @pattern ESCAPE '\' OR body LIKE @pattern ESCAPE '\'
            ORDER BY id DESC
            LIMIT @limit;
            """;
        command.Parameters.AddWithValue("@pattern", $"%{escaped}%");
        command.Parameters.AddWithValue("@limit", limit);
        using var reader = command.ExecuteReader();
        var records = new List<NoteRecord>();
        while (reader.Read())
        {
            records.Add(ReadRecord(reader));
        }
        return records;
    }

    public bool Update(long id, string title, string body, bool pinned, DateTimeOffset? timestampUtc = null)
    {
        Validate(title, body);
        var now = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            UPDATE notes
            SET title = @title, body = @body, pinned = @pinned, updated_utc = @updated
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@title", title);
        command.Parameters.AddWithValue("@body", body);
        command.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        command.Parameters.AddWithValue("@updated", now.ToString("O", CultureInfo.InvariantCulture));
        return command.ExecuteNonQuery() == 1;
    }

    public bool Delete(long id)
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText = "DELETE FROM notes WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);
        return command.ExecuteNonQuery() == 1;
    }

    public int Count()
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM notes;";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Validate(string title, string body)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        if (title.Length is < 1 or > 100)
        {
            throw new ArgumentException("Title length must be between 1 and 100 characters.", nameof(title));
        }
        if (body.Length > 2000)
        {
            throw new ArgumentException("Body length cannot exceed 2000 characters.", nameof(body));
        }
    }

    private static NoteRecord ReadRecord(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt64(3) == 1,
            DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}

public static class SqliteBackup
{
    public static BackupInfo Verify(string backupPath)
    {
        if (string.IsNullOrWhiteSpace(backupPath))
        {
            throw new ArgumentException("A backup path is required.", nameof(backupPath));
        }
        var fullPath = Path.GetFullPath(backupPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The SQLite backup file does not exist.", fullPath);
        }

        try
        {
            using var connection = new SqliteConnection(SqliteDatabase.BuildConnectionString(fullPath, SqliteOpenMode.ReadOnly));
            connection.Open();
            var integrity = ReadIntegrityCheck(connection);
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The SQLite backup failed its integrity check.");
            }

            var version = SqliteDatabase.GetUserVersion(connection, transaction: null);
            if (version < 0 || version > SqliteDatabase.CurrentSchemaVersion)
            {
                throw new SchemaVersionException(version, SqliteDatabase.CurrentSchemaVersion);
            }

            using var countCommand = connection.CreateCommand();
            countCommand.CommandText = "SELECT COUNT(*) FROM notes;";
            var noteCount = Convert.ToInt32(countCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
            return new BackupInfo(version, noteCount, integrity);
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("The SQLite backup is corrupt or not a SQLite database.", ex);
        }
    }

    public static BackupInfo Create(SqliteDatabase source, string backupPath)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(backupPath))
        {
            throw new ArgumentException("A backup path is required.", nameof(backupPath));
        }

        var fullPath = Path.GetFullPath(backupPath);
        if (string.Equals(fullPath, source.DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The backup path must differ from the live database path.");
        }
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var destination = new SqliteConnection(SqliteDatabase.BuildConnectionString(tempPath, SqliteOpenMode.ReadWriteCreate)))
            {
                destination.Open();
                source.Connection.BackupDatabase(destination);
            }

            var info = Verify(tempPath);
            File.Move(tempPath, fullPath, overwrite: true);
            return info;
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("The online SQLite backup could not be completed.", ex);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    public static BackupInfo Restore(string backupPath, string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            throw new ArgumentException("A destination path is required.", nameof(destinationPath));
        }

        var fullBackupPath = Path.GetFullPath(backupPath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        if (string.Equals(fullBackupPath, fullDestinationPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The restore destination must differ from the backup path.");
        }

        // Validate before touching the destination so corrupt or future-schema input fails closed.
        var backupInfo = Verify(fullBackupPath);
        var directory = Path.GetDirectoryName(fullDestinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullDestinationPath + "." + Guid.NewGuid().ToString("N") + ".restore.tmp";
        try
        {
            using (var source = new SqliteConnection(SqliteDatabase.BuildConnectionString(fullBackupPath, SqliteOpenMode.ReadOnly)))
            using (var destination = new SqliteConnection(SqliteDatabase.BuildConnectionString(tempPath, SqliteOpenMode.ReadWriteCreate)))
            {
                source.Open();
                destination.Open();
                source.BackupDatabase(destination);
            }

            var restored = Verify(tempPath);
            if (restored.SchemaVersion != backupInfo.SchemaVersion || restored.NoteCount != backupInfo.NoteCount)
            {
                throw new InvalidDataException("The restored copy did not match the verified backup.");
            }

            File.Move(tempPath, fullDestinationPath, overwrite: true);
            DeleteSidecar(fullDestinationPath + "-wal");
            DeleteSidecar(fullDestinationPath + "-shm");
            return restored;
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("The SQLite restore could not be completed.", ex);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static string ReadIntegrityCheck(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void DeleteSidecar(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
