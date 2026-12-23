namespace NOVA.Contracts.Authorization;

/// <summary>One persisted permission grant for a principal.</summary>
/// <param name="PrincipalId">Normalized principal identifier.</param>
/// <param name="Permission">Validated lowercase dot-separated permission identifier.</param>
/// <param name="GrantedAtUtc">UTC time the permission was last granted.</param>
/// <param name="GrantedBy">Safe actor label that granted the permission.</param>
public sealed record PermissionGrantRecord(
    string PrincipalId,
    string Permission,
    DateTimeOffset GrantedAtUtc,
    string GrantedBy);

/// <summary>
/// Snapshot of stored permission grants for one principal. A failed load fails
/// closed: <see cref="LoadSucceeded"/> is false and no grants are effective.
/// </summary>
/// <param name="SchemaVersion">Permission storage contract schema version.</param>
/// <param name="PrincipalId">Normalized principal identifier.</param>
/// <param name="Grants">Grants ordered by permission identifier.</param>
/// <param name="LoadSucceeded">True only when stored grants were read successfully.</param>
/// <param name="Message">Safe summary text; never contains credentials or raw storage content.</param>
public sealed record PermissionSnapshot(
    string SchemaVersion,
    string PrincipalId,
    IReadOnlyList<PermissionGrantRecord> Grants,
    bool LoadSucceeded,
    string Message)
{
    /// <summary>Returns true when a valid stored grant exists for the exact permission.</summary>
    /// <param name="permission">Permission identifier to check.</param>
    /// <returns>True when granted and the snapshot loaded successfully.</returns>
    public bool HasPermission(string permission) =>
        LoadSucceeded
        && Grants.Any(grant => string.Equals(grant.Permission, permission, StringComparison.Ordinal));
}

/// <summary>Result of granting or revoking one permission.</summary>
/// <param name="Succeeded">True when the mutation was validated and applied.</param>
/// <param name="Code">Stable machine-readable outcome code.</param>
/// <param name="Message">Safe explanation for display or diagnostics.</param>
/// <param name="Grant">Granted permission record when a grant succeeded.</param>
public sealed record PermissionMutationResult(
    bool Succeeded,
    string Code,
    string Message,
    PermissionGrantRecord? Grant = null)
{
    /// <summary>Creates a successful permission mutation result.</summary>
    /// <param name="code">Stable outcome code.</param>
    /// <param name="message">Safe explanation.</param>
    /// <param name="grant">Granted record when applicable.</param>
    /// <returns>Successful result.</returns>
    public static PermissionMutationResult Success(
        string code,
        string message,
        PermissionGrantRecord? grant = null) =>
        new(true, code, message, grant);

    /// <summary>Creates a failed permission mutation result.</summary>
    /// <param name="code">Stable failure code.</param>
    /// <param name="message">Safe explanation.</param>
    /// <returns>Failed result.</returns>
    public static PermissionMutationResult Failure(string code, string message) =>
        new(false, code, message);
}

/// <summary>
/// Persistence port for explicit permission grants. Stores only validated permission
/// names and timestamps; it never stores secrets, scripts or commands.
/// </summary>
public interface IPermissionStore
{
    /// <summary>Loads all stored grants for a principal.</summary>
    /// <param name="principalId">Normalized principal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A fail-closed snapshot of stored grants.</returns>
    Task<PermissionSnapshot> LoadAsync(
        string principalId,
        CancellationToken cancellationToken = default);

    /// <summary>Stores or refreshes one validated permission grant.</summary>
    /// <param name="grant">Validated grant to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mutation outcome.</returns>
    Task<PermissionMutationResult> GrantAsync(
        PermissionGrantRecord grant,
        CancellationToken cancellationToken = default);

    /// <summary>Removes one stored permission grant when present.</summary>
    /// <param name="principalId">Normalized principal identifier.</param>
    /// <param name="permission">Validated permission identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mutation outcome.</returns>
    Task<PermissionMutationResult> RevokeAsync(
        string principalId,
        string permission,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Application-facing permission service. It validates permission identifiers against
/// capability metadata, rejects unknown and privilege-bearing permissions, persists
/// explicit grants and fails closed when the backing store cannot be read.
/// </summary>
public interface IPermissionService
{
    /// <summary>Returns all permission identifiers currently declared by registered capabilities.</summary>
    /// <returns>Sorted unique declared permission identifiers.</returns>
    IReadOnlyList<string> GetDeclaredPermissions();

    /// <summary>Returns whether a permission identifier is declared by any registered capability.</summary>
    /// <param name="permission">Permission identifier to check.</param>
    /// <returns>True when declared by a registered capability descriptor.</returns>
    bool IsDeclaredPermission(string permission);

    /// <summary>Loads effective grants for a principal.</summary>
    /// <param name="principalId">Principal identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Fail-closed permission snapshot.</returns>
    Task<PermissionSnapshot> GetPermissionsAsync(
        string principalId,
        CancellationToken cancellationToken = default);

    /// <summary>Grants a declared, non-privileged permission to a principal.</summary>
    /// <param name="principalId">Principal identifier.</param>
    /// <param name="permission">Declared permission identifier.</param>
    /// <param name="grantedBy">Safe actor label; defaults to <c>user</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The grant outcome.</returns>
    Task<PermissionMutationResult> GrantAsync(
        string principalId,
        string permission,
        string grantedBy = "user",
        CancellationToken cancellationToken = default);

    /// <summary>Revokes a stored permission grant from a principal.</summary>
    /// <param name="principalId">Principal identifier.</param>
    /// <param name="permission">Permission identifier to revoke.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The revoke outcome.</returns>
    Task<PermissionMutationResult> RevokeAsync(
        string principalId,
        string permission,
        CancellationToken cancellationToken = default);
}
