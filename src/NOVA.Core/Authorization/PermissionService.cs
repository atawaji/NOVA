using NOVA.Core.Activity;
using System.Globalization;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;

namespace NOVA.Core.Authorization;

/// <summary>
/// Application-facing permission service over the capability registry and a
/// persistent permission store. Only permissions declared by registered capability
/// metadata may be granted, privilege-bearing permissions are rejected and unknown
/// permissions are denied by default. Store read failures fail closed.
/// </summary>
public sealed class PermissionService : IPermissionService
{
    private readonly ICapabilityRegistry _registry;
    private readonly IPermissionStore _store;
    private readonly IActivityService? _activity;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates a permission service.</summary>
    /// <param name="registry">Capability registry supplying declared permissions.</param>
    /// <param name="store">Persistence store for explicit grants.</param>
    /// <param name="activity">Optional activity service for privacy-safe audit events.</param>
    /// <param name="timeProvider">Optional clock for deterministic testing.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> or <paramref name="store"/> is null.</exception>
    public PermissionService(
        ICapabilityRegistry registry,
        IPermissionStore store,
        IActivityService? activity = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(store);
        _registry = registry;
        _store = store;
        _activity = activity;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetDeclaredPermissions()
    {
        var snapshot = _registry.GetSnapshot();
        return snapshot.Entries
            .SelectMany(entry => entry.Descriptor.RequiredPermissions)
            .Where(AuthorizationSyntax.IsValidPermission)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();
    }

    /// <inheritdoc />
    public bool IsDeclaredPermission(string permission)
    {
        if (!AuthorizationSyntax.IsValidPermission(permission))
        {
            return false;
        }

        return _registry.GetSnapshot().Entries
            .Any(entry => entry.Descriptor.RequiredPermissions
                .Contains(permission, StringComparer.Ordinal));
    }

    /// <inheritdoc />
    public async Task<PermissionSnapshot> GetPermissionsAsync(
        string principalId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = AuthorizationSyntax.NormalizePrincipal(principalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            return new PermissionSnapshot(
                AuthorizationContract.CurrentSchemaVersion,
                principal,
                Array.Empty<PermissionGrantRecord>(),
                LoadSucceeded: false,
                "A valid principal identifier is required; permissions are denied by default.");
        }

        try
        {
            var snapshot = await _store.LoadAsync(principal, cancellationToken).ConfigureAwait(false);
            if (snapshot is null || !snapshot.LoadSucceeded)
            {
                return new PermissionSnapshot(
                    AuthorizationContract.CurrentSchemaVersion,
                    principal,
                    Array.Empty<PermissionGrantRecord>(),
                    LoadSucceeded: false,
                    AuthorizationSyntax.SanitizeMessage(
                        snapshot?.Message,
                        "Permission grants could not be loaded; permissions are denied by default."));
            }

            var declared = GetDeclaredPermissions().ToHashSet(StringComparer.Ordinal);
            var grants = snapshot.Grants
                .Where(grant =>
                    grant is not null
                    && string.Equals(grant.PrincipalId, principal, StringComparison.Ordinal)
                    && AuthorizationSyntax.IsValidPermission(grant.Permission)
                    && !AuthorizationSyntax.IsPrivilegedPermission(grant.Permission)
                    && declared.Contains(grant.Permission))
                .OrderBy(grant => grant.Permission, StringComparer.Ordinal)
                .ToArray();
            return new PermissionSnapshot(
                AuthorizationContract.CurrentSchemaVersion,
                principal,
                grants,
                LoadSucceeded: true,
                "Permission grants loaded.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new PermissionSnapshot(
                AuthorizationContract.CurrentSchemaVersion,
                principal,
                Array.Empty<PermissionGrantRecord>(),
                LoadSucceeded: false,
                "Permission grants could not be loaded; permissions are denied by default.");
        }
    }

    /// <inheritdoc />
    public async Task<PermissionMutationResult> GrantAsync(
        string principalId,
        string permission,
        string grantedBy = "user",
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = AuthorizationSyntax.NormalizePrincipal(principalId);
        if (!AuthorizationSyntax.IsValidPrincipal(principal))
        {
            return await CompleteAsync(
                PermissionMutationResult.Failure(
                    "principal_invalid",
                    "A valid principal identifier is required."),
                principal,
                permission ?? string.Empty,
                "user",
                "grant").ConfigureAwait(false);
        }

        if (!AuthorizationSyntax.IsValidPermission(permission))
        {
            return await CompleteAsync(
                PermissionMutationResult.Failure(
                    "permission_invalid",
                    "Permission must be a lowercase dot-separated identifier."),
                principal,
                permission ?? string.Empty,
                grantedBy,
                "grant").ConfigureAwait(false);
        }

        if (AuthorizationSyntax.IsPrivilegedPermission(permission))
        {
            return await CompleteAsync(
                PermissionMutationResult.Failure(
                    "privilege_not_allowed",
                    "Elevation, administrative and credential permissions are not permitted."),
                principal,
                permission,
                grantedBy,
                "grant").ConfigureAwait(false);
        }

        if (!IsDeclaredPermission(permission))
        {
            return await CompleteAsync(
                PermissionMutationResult.Failure(
                    "permission_unknown",
                    "The permission is not declared by any registered capability; unknown permissions are denied by default."),
                principal,
                permission,
                grantedBy,
                "grant").ConfigureAwait(false);
        }

        var actor = AuthorizationSyntax.SanitizeActor(grantedBy, "user");
        var grant = new PermissionGrantRecord(
            principal,
            permission,
            _timeProvider.GetUtcNow(),
            actor);
        PermissionMutationResult result;
        try
        {
            var stored = await _store.GrantAsync(grant, cancellationToken).ConfigureAwait(false);
            result = stored is not null && stored.Succeeded
                ? PermissionMutationResult.Success(
                    "permission_granted",
                    "Permission granted.",
                    stored.Grant ?? grant)
                : PermissionMutationResult.Failure(
                    AuthorizationSyntax.SanitizeCode(stored?.Code, "permission_store_failed"),
                    AuthorizationSyntax.SanitizeMessage(
                        stored?.Message,
                        "The permission could not be persisted; the permission remains denied."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            result = PermissionMutationResult.Failure(
                "permission_store_failed",
                "The permission could not be persisted; the permission remains denied.");
        }

        await CompleteAsync(result, principal, permission, actor, "grant").ConfigureAwait(false);
        return result;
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
            return await CompleteAsync(
                PermissionMutationResult.Failure(
                    "principal_invalid",
                    "A valid principal identifier is required."),
                principal,
                permission ?? string.Empty,
                "user",
                "revoke").ConfigureAwait(false);
        }

        if (!AuthorizationSyntax.IsValidPermission(permission))
        {
            return await CompleteAsync(
                PermissionMutationResult.Failure(
                    "permission_invalid",
                    "Permission must be a lowercase dot-separated identifier."),
                principal,
                permission ?? string.Empty,
                "user",
                "revoke").ConfigureAwait(false);
        }

        PermissionMutationResult result;
        try
        {
            var stored = await _store.RevokeAsync(principal, permission, cancellationToken).ConfigureAwait(false);
            result = stored is not null && stored.Succeeded
                ? PermissionMutationResult.Success(
                    "permission_revoked",
                    "Permission revoked.")
                : PermissionMutationResult.Failure(
                    AuthorizationSyntax.SanitizeCode(stored?.Code, "permission_store_failed"),
                    AuthorizationSyntax.SanitizeMessage(
                        stored?.Message,
                        "The permission revocation could not be persisted; the stored grant state is unchanged."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            result = PermissionMutationResult.Failure(
                "permission_store_failed",
                "The permission revocation could not be persisted; the stored grant state is unchanged.");
        }

        await CompleteAsync(result, principal, permission, "user", "revoke").ConfigureAwait(false);
        return result;
    }

    private async Task<PermissionMutationResult> CompleteAsync(
        PermissionMutationResult result,
        string principal,
        string permission,
        string actor,
        string operation)
    {
        if (_activity is null)
        {
            return result;
        }

        var safePermission = AuthorizationSyntax.IsValidPermission(permission)
            ? permission
            : "invalid";
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["operation"] = operation,
            ["permission"] = safePermission,
            ["principal"] = AuthorizationSyntax.SafePreviewText(principal, "invalid", 128),
            ["resultCode"] = AuthorizationSyntax.SanitizeCode(result.Code, "permission_failed")
        };

        try
        {
            await _activity.RecordAsync(new ActivityEventDraft(
                "authorization",
                "authorization.permission",
                result.Succeeded ? ActivityStatus.Succeeded : ActivityStatus.Denied,
                result.Succeeded ? ActivitySeverity.Information : ActivitySeverity.Warning,
                Actor: AuthorizationSyntax.SanitizeActor(actor, "user"),
                TargetSummary: operation == "revoke" ? "permission revocation" : "permission grant",
                Metadata: metadata)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Activity failures must never alter permission decisions or storage state.
        }

        return result;
    }
}
