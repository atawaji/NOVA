using System.Globalization;
using Microsoft.Data.Sqlite;
using NOVA.Contracts.Learning;

namespace NOVA.Core.Learning;

/// <summary>
/// Thrown when the learning database reports a schema version newer than this
/// build supports. Loading fails closed instead of guessing at the format.
/// </summary>
internal sealed class VocabularySchemaVersionException : InvalidOperationException
{
    internal VocabularySchemaVersionException(long databaseVersion, long supportedVersion)
        : base(
            $"Vocabulary database schema version {databaseVersion.ToString(CultureInfo.InvariantCulture)} is not supported; "
            + $"maximum supported version is {supportedVersion.ToString(CultureInfo.InvariantCulture)}.")
    {
        DatabaseVersion = databaseVersion;
        SupportedVersion = supportedVersion;
    }

    internal long DatabaseVersion { get; }

    internal long SupportedVersion { get; }
}

/// <summary>
/// SQLite-backed storage for learned vocabulary review state. The database uses
/// versioned migrations, WAL mode, parameterized statements and CHECK constraints.
/// It stores phrase mappings and correction evidence only; it never stores or
/// executes scripts or commands.
/// </summary>
internal sealed class VocabularyDatabase : IDisposable
{
    internal const long CurrentSchemaVersion = 1;

    private const string ConnectionTemplate =
        "Data Source={0};Mode={1};Pooling=False;Default Timeout=5";

    private readonly SqliteConnection _connection;
    private bool _disposed;

    private VocabularyDatabase(string databasePath, SqliteConnection connection)
    {
        DatabasePath = databasePath;
        _connection = connection;
    }

    internal string DatabasePath { get; }

    internal static VocabularyDatabase Open(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connection = new SqliteConnection(string.Format(
            CultureInfo.InvariantCulture,
            ConnectionTemplate,
            fullPath,
            SqliteOpenMode.ReadWriteCreate));
        try
        {
            connection.Open();
            ConfigureConnection(connection);

            var version = GetUserVersion(connection, transaction: null);
            if (version < 0 || version > CurrentSchemaVersion)
            {
                throw new VocabularySchemaVersionException(version, CurrentSchemaVersion);
            }

            if (version < CurrentSchemaVersion)
            {
                ApplyMigrations(connection, version);
            }

            return new VocabularyDatabase(fullPath, connection);
        }
        catch (SqliteException ex)
        {
            connection.Dispose();
            throw new InvalidDataException(
                "The vocabulary database is corrupt, unreadable or not a SQLite database.",
                ex);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    internal IReadOnlyList<VocabularyEntry> LoadPhrases()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT phrase, intent_id, state, observations, confidence, first_seen_utc, last_seen_utc
            FROM vocabulary_phrases
            ORDER BY phrase;
            """;

        using var reader = command.ExecuteReader();
        var entries = new List<VocabularyEntry>();
        while (reader.Read())
        {
            entries.Add(new VocabularyEntry(
                reader.GetString(0),
                reader.GetString(1),
                ParseState(reader.GetString(2)),
                reader.GetInt32(3),
                reader.GetDouble(4),
                ParseTimestamp(reader.GetString(5)),
                ParseTimestamp(reader.GetString(6))));
        }

        return entries;
    }

    internal IReadOnlyList<VocabularyCorrection> LoadCorrections()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            SELECT at_utc, input, previous_intent_id, corrected_intent_id, state
            FROM vocabulary_corrections
            ORDER BY id;
            """;

        using var reader = command.ExecuteReader();
        var corrections = new List<VocabularyCorrection>();
        while (reader.Read())
        {
            corrections.Add(new VocabularyCorrection(
                ParseTimestamp(reader.GetString(0)),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                ParseState(reader.GetString(4))));
        }

        return corrections;
    }

    internal void UpsertPhrase(VocabularyEntry entry, SqliteTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO vocabulary_phrases (
                phrase, intent_id, state, observations, confidence, first_seen_utc, last_seen_utc)
            VALUES (@phrase, @intent, @state, @observations, @confidence, @first, @last)
            ON CONFLICT(phrase) DO UPDATE SET
                intent_id = excluded.intent_id,
                state = excluded.state,
                observations = excluded.observations,
                confidence = excluded.confidence,
                first_seen_utc = excluded.first_seen_utc,
                last_seen_utc = excluded.last_seen_utc;
            """;
        command.Parameters.AddWithValue("@phrase", entry.Phrase);
        command.Parameters.AddWithValue("@intent", entry.IntentId);
        command.Parameters.AddWithValue("@state", entry.State.ToString());
        command.Parameters.AddWithValue("@observations", entry.Observations);
        command.Parameters.AddWithValue("@confidence", entry.Confidence);
        command.Parameters.AddWithValue("@first", FormatTimestamp(entry.FirstSeen));
        command.Parameters.AddWithValue("@last", FormatTimestamp(entry.LastSeen));
        command.ExecuteNonQuery();
    }

    internal void SavePhraseAndCorrection(VocabularyEntry entry, VocabularyCorrection correction)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(correction);
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var transaction = _connection.BeginTransaction();
        try
        {
            UpsertPhrase(entry, transaction);
            AppendCorrection(correction, transaction);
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

    internal bool DeletePhrase(string phrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phrase);
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM vocabulary_phrases WHERE phrase = @phrase;";
        command.Parameters.AddWithValue("@phrase", phrase);
        return command.ExecuteNonQuery() > 0;
    }

    internal void AppendCorrection(VocabularyCorrection correction, SqliteTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(correction);
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO vocabulary_corrections (
                at_utc, input, previous_intent_id, corrected_intent_id, state)
            VALUES (@at, @input, @previous, @corrected, @state);
            """;
        command.Parameters.AddWithValue("@at", FormatTimestamp(correction.At));
        command.Parameters.AddWithValue("@input", correction.Input);
        command.Parameters.AddWithValue(
            "@previous",
            (object?)correction.PreviousIntentId ?? DBNull.Value);
        command.Parameters.AddWithValue("@corrected", correction.CorrectedIntentId);
        command.Parameters.AddWithValue("@state", correction.State.ToString());
        command.ExecuteNonQuery();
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

    private static void ApplyMigrations(SqliteConnection connection, long currentVersion)
    {
        using var transaction = connection.BeginTransaction();
        try
        {
            if (currentVersion < 1)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    CREATE TABLE vocabulary_phrases (
                        phrase TEXT PRIMARY KEY NOT NULL CHECK (length(phrase) BETWEEN 1 AND 200),
                        intent_id TEXT NOT NULL CHECK (length(intent_id) BETWEEN 1 AND 128),
                        state TEXT NOT NULL CHECK (state IN ('Suggested', 'Observed', 'Approved', 'Rejected')),
                        observations INTEGER NOT NULL CHECK (observations >= 1),
                        confidence REAL NOT NULL CHECK (confidence >= 0.0 AND confidence <= 1.0),
                        first_seen_utc TEXT NOT NULL,
                        last_seen_utc TEXT NOT NULL
                    );
                    CREATE INDEX ix_vocabulary_phrases_state ON vocabulary_phrases (state);
                    CREATE TABLE vocabulary_corrections (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        at_utc TEXT NOT NULL,
                        input TEXT NOT NULL CHECK (length(input) BETWEEN 1 AND 200),
                        previous_intent_id TEXT NULL CHECK (
                            previous_intent_id IS NULL OR length(previous_intent_id) BETWEEN 1 AND 128),
                        corrected_intent_id TEXT NOT NULL CHECK (length(corrected_intent_id) BETWEEN 1 AND 128),
                        state TEXT NOT NULL CHECK (state IN ('Suggested', 'Observed', 'Approved', 'Rejected'))
                    );
                    CREATE INDEX ix_vocabulary_corrections_at_utc ON vocabulary_corrections (at_utc);
                    """;
                command.ExecuteNonQuery();
            }

            SetUserVersion(connection, transaction, CurrentSchemaVersion);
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

    private static void ConfigureConnection(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL;";
        command.ExecuteNonQuery();

        using var journal = connection.CreateCommand();
        journal.CommandText = "PRAGMA journal_mode = WAL;";
        journal.ExecuteScalar();
    }

    private static long GetUserVersion(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version;";
        var scalar = command.ExecuteScalar();
        return scalar is null ? 0L : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private static void SetUserVersion(SqliteConnection connection, SqliteTransaction transaction, long version)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA user_version = {version.ToString(CultureInfo.InvariantCulture)};";
        command.ExecuteNonQuery();
    }

    private static VocabularyLearningState ParseState(string value) =>
        Enum.TryParse<VocabularyLearningState>(value, ignoreCase: true, out var state)
            ? state
            : VocabularyLearningState.Suggested;

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
