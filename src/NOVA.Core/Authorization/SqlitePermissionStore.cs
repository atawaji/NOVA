using System.Globalization;
using Microsoft.Data.Sqlite;
using NOVA.Contracts.Authorization;

namespace NOVA.Core.Authorization;

/// <summary>
/// Versioned SQLite permission store for explicit principal grants. The database
/// uses schema version 1, WAL mode, parameterized statements and CHECK constraints.
/// It stores only normalized principal identifiers, validated permission names,
/// timestamps and safe actor labels; it never stores credentials or secrets.
/// Corrupt, unreadable or newer-schema databases fail closed.
/// </summary>
public sealed class SqlitePermissionStore : IPermissionStore, IDisposable
{
    /// <summary>Schema version supported by this build.</summary>
    public const long CurrentSchemaVersion = 1;

    private const string ConnectionTemplate =
        "Data Source={0};Mode={1};Pooling=False;Default Timeout=5";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _connection;
    private bool _disposed;

    /// <summary>Creates a permission store rooted at a SQLite database path.</summary>
    /// <param name="databasePath">Path to the local permission database; created on first use.</param>
    /// <exception cref="ArgumentException"><paramref name="databasePath"/> is null or whitespace.</exception>
    public SqlitePermissionStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        DatabasePath = Path.GetFullPath(databasePath);
    }

    /// <summary>Full path of the local permission database.</summary>
    public string DatabasePath { get; }

    /// <inheritdoc />
    public async Task<PermissionSnapshot> LoadAsync(
        string principalId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = AuthorizationSyntax.NormalizePrincipal(principalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            return FailureSnapshot(
                principal,
                "A valid principal identifier is required; permissions are denied by default.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!TryEnsureConnection(out var failure))
            {
                return FailureSnapshot(principal, failure);
            }

            try
            {
                using var command = _connection!.CreateCommand();
                command.CommandText =
                    """
                    SELECT permission, granted_at_utc, granted_by
                    FROM permission_grants
                    WHERE principal_id = @principal
                    ORDER BY permission;
                    """;
                command.Parameters.AddWithValue("@principal", principal);

                using var reader = command.ExecuteReader();
                var grants = new List<PermissionGrantRecord>();
                while (reader.Read())
                {
                    if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2))
                    {
                        return FailureSnapshot(
                            principal,
                            "The permission database contains invalid grant data; permissions are denied by default.");
                    }

                    var permission = reader.GetString(0);
                    if (!AuthorizationSyntax.IsValidPermission(permission)
                        || AuthorizationSyntax.IsPrivilegedPermission(permission))
                    {
                        return FailureSnapshot(
                            principal,
                            "The permission database contains an invalid permission grant; permissions are denied by default.");
                    }

                    if (!TryParseTimestamp(reader.GetString(1), out var grantedAt))
                    {
                        return FailureSnapshot(
                            principal,
                            "The permission database contains an invalid timestamp; permissions are denied by default.");
                    }

                    var grantedBy = AuthorizationSyntax.SanitizeActor(reader.GetString(2), "user");
                    grants.Add(new PermissionGrantRecord(principal, permission, grantedAt, grantedBy));
                }

                return new PermissionSnapshot(
                    AuthorizationContract.CurrentSchemaVersion,
                    principal,
                    grants,
                    LoadSucceeded: true,
                    "Permission grants loaded.");
            }
            catch (SqliteException)
            {
                return FailureSnapshot(
                    principal,
                    "The permission database could not be read; permissions are denied by default.");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<PermissionMutationResult> GrantAsync(
        PermissionGrantRecord grant,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (grant is null)
        {
            return PermissionMutationResult.Failure(
                "permission_invalid",
                "A permission grant record is required.");
        }

        var principal = AuthorizationSyntax.NormalizePrincipal(grant.PrincipalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            return PermissionMutationResult.Failure(
                "principal_invalid",
                "A valid principal identifier is required.");
        }

        if (!AuthorizationSyntax.IsValidPermission(grant.Permission))
        {
            return PermissionMutationResult.Failure(
                "permission_invalid",
                "Permission must be a lowercase dot-separated identifier.");
        }

        if (AuthorizationSyntax.IsPrivilegedPermission(grant.Permission))
        {
            return PermissionMutationResult.Failure(
                "privilege_not_allowed",
                "Elevation, administrative and credential permissions are not permitted.");
        }

        var actor = AuthorizationSyntax.SanitizeActor(grant.GrantedBy, "user");
        var normalized = new PermissionGrantRecord(
            principal,
            grant.Permission,
            grant.GrantedAtUtc.ToUniversalTime(),
            actor);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!TryEnsureConnection(out var failure))
            {
                return PermissionMutationResult.Failure("permission_store_unavailable", failure);
            }

            try
            {
                using var command = _connection!.CreateCommand();
                command.CommandText =
                    """
                    INSERT INTO permission_grants (
                        principal_id, permission, granted_at_utc, granted_by)
                    VALUES (@principal, @permission, @grantedAt, @grantedBy)
                    ON CONFLICT(principal_id, permission) DO UPDATE SET
                        granted_at_utc = excluded.granted_at_utc,
                        granted_by = excluded.granted_by;
                    """;
                command.Parameters.AddWithValue("@principal", normalized.PrincipalId);
                command.Parameters.AddWithValue("@permission", normalized.Permission);
                command.Parameters.AddWithValue("@grantedAt", FormatTimestamp(normalized.GrantedAtUtc));
                command.Parameters.AddWithValue("@grantedBy", normalized.GrantedBy);
                command.ExecuteNonQuery();
                return PermissionMutationResult.Success(
                    "permission_granted",
                    "Permission grant persisted.",
                    normalized);
            }
            catch (SqliteException)
            {
                return PermissionMutationResult.Failure(
                    "permission_store_unavailable",
                    "The permission grant could not be persisted; the permission remains denied.");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<PermissionMutationResult> RevokeAsync(
        string principalId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = AuthorizationSyntax.NormalizePrincipal(principalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            return PermissionMutationResult.Failure(
                "principal_invalid",
                "A valid principal identifier is required.");
        }

        if (!AuthorizationSyntax.IsValidPermission(permission))
        {
            return PermissionMutationResult.Failure(
                "permission_invalid",
                "Permission must be a lowercase dot-separated identifier.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!TryEnsureConnection(out var failure))
            {
                return PermissionMutationResult.Failure("permission_store_unavailable", failure);
            }

            try
            {
                using var command = _connection!.CreateCommand();
                command.CommandText =
                    """
                    DELETE FROM permission_grants
                    WHERE principal_id = @principal AND permission = @permission;
                    """;
                command.Parameters.AddWithValue("@principal", principal);
                command.Parameters.AddWithValue("@permission", permission);
                var removed = command.ExecuteNonQuery();
                return PermissionMutationResult.Success(
                    "permission_revoked",
                    removed > 0
                        ? "Permission grant removed."
                        : "No stored grant was present; the permission remains denied.");
            }
            catch (SqliteException)
            {
                return PermissionMutationResult.Failure(
                    "permission_store_unavailable",
                    "The permission revocation could not be persisted; the stored grant state is unchanged.");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Closes the SQLite connection and releases resources.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connection?.Dispose();
        _connection = null;
        _gate.Dispose();
    }

    private static PermissionSnapshot FailureSnapshot(string principal, string message) =>
        new(
            AuthorizationContract.CurrentSchemaVersion,
            principal,
            Array.Empty<PermissionGrantRecord>(),
            LoadSucceeded: false,
            message);

    private bool TryEnsureConnection(out string failure)
    {
        failure = "The permission database is unavailable; permissions are denied by default.";
        if (_connection is not null)
        {
            return true;
        }

        var directory = Path.GetDirectoryName(DatabasePath);
        SqliteConnection? connection = null;
        try
        {
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            connection = new SqliteConnection(string.Format(
                CultureInfo.InvariantCulture,
                ConnectionTemplate,
                DatabasePath,
                SqliteOpenMode.ReadWriteCreate));
            connection.Open();
            ConfigureConnection(connection);

            var version = GetUserVersion(connection);
            if (version < 0 || version > CurrentSchemaVersion)
            {
                failure = "The permission database uses an unsupported schema version; permissions are denied by default.";
                connection.Dispose();
                return false;
            }

            if (version < CurrentSchemaVersion)
            {
                ApplyMigrations(connection);
            }

            _connection = connection;
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            connection?.Dispose();
            failure = "The permission database is corrupt or unreadable; permissions are denied by default.";
            return false;
        }
    }

    private static void ApplyMigrations(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        try
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    """
                    CREATE TABLE IF NOT EXISTS permission_grants (
                        principal_id TEXT NOT NULL CHECK (length(principal_id) BETWEEN 1 AND 128),
                        permission TEXT NOT NULL CHECK (length(permission) BETWEEN 1 AND 100),
                        granted_at_utc TEXT NOT NULL CHECK (length(granted_at_utc) BETWEEN 1 AND 64),
                        granted_by TEXT NOT NULL CHECK (length(granted_by) BETWEEN 1 AND 100),
                        PRIMARY KEY (principal_id, permission)
                    );
                    """;
                command.ExecuteNonQuery();
            }

            using (var version = connection.CreateCommand())
            {
                version.Transaction = transaction;
                version.CommandText =
                    $"PRAGMA user_version = {CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture)};";
                version.ExecuteNonQuery();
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

    private static long GetUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var scalar = command.ExecuteScalar();
        return scalar is null ? 0L : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static bool TryParseTimestamp(string value, out DateTimeOffset timestamp)
    {
        try
        {
            timestamp = DateTimeOffset.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
            return true;
        }
        catch (FormatException)
        {
            timestamp = default;
            return false;
        }
    }
}