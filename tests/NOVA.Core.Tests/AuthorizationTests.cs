using System.Globalization;
using Microsoft.Data.Sqlite;
using NOVA.Contracts.Activity;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;
using NOVA.Core.Authorization;
using NOVA.Core.Execution;
using Xunit;

namespace NOVA.Core.Tests;

public sealed class AuthorizationTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "NOVA.Core.Tests",
        Guid.NewGuid().ToString("N"));

    private readonly List<SqlitePermissionStore> _stores = [];

    public void Dispose()
    {
        foreach (var store in _stores)
        {
            store.Dispose();
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Policy_allow_deny_matrix_enforces_permissions_and_confirmation()
    {
        var engine = new PlanPolicyEngine();
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var readDescriptor = AuthorizationTestSupport.Descriptor("test.read");
        var readPlan = AuthorizationTestSupport.ManualPlan(readDescriptor);

        var missingRead = engine.Evaluate(
            Request(readPlan),
            Snapshot("local-user"),
            null,
            clock.GetUtcNow());

        Assert.False(missingRead.Decision.IsAllowed);
        Assert.Equal("permission_missing", missingRead.Decision.ReasonCode);
        Assert.Equal(new[] { "test.read" }, missingRead.Decision.MissingPermissions.ToArray());
        Assert.True(missingRead.Audit.ConfirmationRequired == false);
        Assert.Equal("not_required", missingRead.Audit.ConfirmationCode);
        Assert.Equal(readPlan.PlanHash, missingRead.Audit.PlanHash);
        Assert.Equal(1, missingRead.Audit.RequiredPermissionCount);
        Assert.Equal(1, missingRead.Audit.MissingPermissionCount);

        var allowedRead = engine.Evaluate(
            Request(readPlan),
            Snapshot("local-user", "test.read"),
            null,
            clock.GetUtcNow());

        Assert.True(allowedRead.Decision.IsAllowed);
        Assert.Equal("authorized", allowedRead.Decision.ReasonCode);
        Assert.Equal(CapabilityRiskLevel.ReadOnly, allowedRead.Audit.HighestRisk);
        Assert.Equal(1, allowedRead.Audit.StepCount);
        Assert.True(allowedRead.Audit.IsAllowed);
        Assert.Equal("not_required", allowedRead.Audit.ConfirmationCode);
        Assert.Equal(clock.GetUtcNow(), allowedRead.Audit.DecidedUtc);

        var writeDescriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var writePlan = AuthorizationTestSupport.ManualPlan(writeDescriptor);

        var missingWrite = engine.Evaluate(
            Request(writePlan),
            Snapshot("local-user"),
            null,
            clock.GetUtcNow());
        Assert.False(missingWrite.Decision.IsAllowed);
        Assert.Equal("permission_missing", missingWrite.Decision.ReasonCode);
        Assert.Equal(new[] { "test.write" }, missingWrite.Decision.MissingPermissions.ToArray());

        var noConfirmation = engine.Evaluate(
            Request(writePlan),
            Snapshot("local-user", "test.write"),
            null,
            clock.GetUtcNow());
        Assert.False(noConfirmation.Decision.IsAllowed);
        Assert.Equal("confirmation_required", noConfirmation.Decision.ReasonCode);
        Assert.True(noConfirmation.Audit.ConfirmationRequired);
        Assert.False(noConfirmation.Audit.ConfirmationProvided);
        Assert.Equal("confirmation_required", noConfirmation.Audit.ConfirmationCode);

        var confirmed = engine.Evaluate(
            Request(writePlan, token: "opaque-token"),
            Snapshot("local-user", "test.write"),
            ConfirmationValidationResult.Valid(),
            clock.GetUtcNow());
        Assert.True(confirmed.Decision.IsAllowed);
        Assert.Equal("authorized", confirmed.Decision.ReasonCode);
        Assert.True(confirmed.Audit.ConfirmationProvided);
        Assert.Equal("confirmation_valid", confirmed.Audit.ConfirmationCode);
        Assert.Equal(CapabilityRiskLevel.LowImpactWrite, confirmed.Audit.HighestRisk);
    }

    [Theory]
    [InlineData(CapabilityRiskLevel.LowImpactWrite)]
    [InlineData(CapabilityRiskLevel.Moderate)]
    [InlineData(CapabilityRiskLevel.HighImpact)]
    public void Policy_requires_confirmation_for_all_side_effecting_risk_tiers(
        CapabilityRiskLevel risk)
    {
        var engine = new PlanPolicyEngine();
        var descriptor = AuthorizationTestSupport.Descriptor("test.write", risk: risk);
        var plan = AuthorizationTestSupport.ManualPlan(descriptor);
        var snapshot = Snapshot("local-user", "test.write");

        var denied = engine.Evaluate(Request(plan), snapshot, null, DateTimeOffset.UnixEpoch);

        Assert.False(denied.Decision.IsAllowed);
        Assert.Equal("confirmation_required", denied.Decision.ReasonCode);
        Assert.True(denied.Audit.ConfirmationRequired);
        Assert.Equal(risk, denied.Audit.HighestRisk);

        var allowed = engine.Evaluate(
            Request(plan, token: "token"),
            snapshot,
            ConfirmationValidationResult.Valid(),
            DateTimeOffset.UnixEpoch);
        Assert.True(allowed.Decision.IsAllowed);
    }

    [Fact]
    public void Policy_invalid_plan_integrity_and_risk_classifications_are_denied_by_default()
    {
        var engine = new PlanPolicyEngine();
        var descriptor = AuthorizationTestSupport.Descriptor("test.read");
        var plan = AuthorizationTestSupport.ManualPlan(descriptor);
        var snapshot = Snapshot("local-user", "test.read");

        Assert.Equal(
            "plan_invalid",
            engine.EvaluatePrerequisites(Request(null!), snapshot).ReasonCode);
        Assert.Equal(
            "plan_invalid",
            engine.EvaluatePrerequisites(Request(plan with { Steps = [] }), snapshot).ReasonCode);

        var invalidStep = plan with { Steps = [null!] };
        Assert.Equal(
            "plan_invalid",
            engine.EvaluatePrerequisites(Request(invalidStep), snapshot).ReasonCode);

        var unsupportedSchema = plan with { SchemaVersion = "2" };
        Assert.Equal(
            "plan_schema_unsupported",
            engine.EvaluatePrerequisites(Request(unsupportedSchema), snapshot).ReasonCode);

        var invalidHash = plan with { PlanHash = "not-a-canonical-hash" };
        Assert.Equal(
            "plan_hash_invalid",
            engine.EvaluatePrerequisites(Request(invalidHash), snapshot).ReasonCode);

        var mismatchedHash = plan with { PlanHash = new string('0', 64) };
        Assert.Equal(
            "plan_hash_mismatch",
            engine.EvaluatePrerequisites(Request(mismatchedHash), snapshot).ReasonCode);

        var changedDescriptor = descriptor with { DisplayName = "Changed definition" };
        var changedDefinition = plan with
        {
            Steps = [plan.Steps[0] with { Descriptor = changedDescriptor }]
        };
        Assert.Equal(
            "plan_definition_changed",
            engine.EvaluatePrerequisites(Request(changedDefinition), snapshot).ReasonCode);

        var unknownRiskDescriptor = descriptor with
        {
            Risk = (CapabilityRiskLevel)999,
            RequiresConfirmation = false
        };
        var unknownRiskPlan = AuthorizationTestSupport.ManualPlan(unknownRiskDescriptor);
        Assert.Equal(
            "risk_unknown",
            engine.EvaluatePrerequisites(Request(unknownRiskPlan), snapshot).ReasonCode);

        var restrictedDescriptor = descriptor with
        {
            Risk = CapabilityRiskLevel.Restricted,
            RequiresConfirmation = true
        };
        var restrictedPlan = AuthorizationTestSupport.ManualPlan(restrictedDescriptor);
        var restricted = engine.EvaluatePrerequisites(Request(restrictedPlan), snapshot);
        Assert.False(restricted.IsAllowed);
        Assert.Equal("risk_restricted", restricted.ReasonCode);

        var oversizedSteps = Enumerable.Range(1, PlanContract.MaxPlanSteps + 1)
            .Select(index => plan.Steps[0] with
            {
                StepId = $"step{index}",
                ExecutionOrder = index
            })
            .ToArray();
        var oversized = plan with { Steps = oversizedSteps };
        Assert.Equal(
            "plan_invalid",
            engine.EvaluatePrerequisites(Request(oversized), snapshot).ReasonCode);
    }

    [Fact]
    public void Policy_invalid_principal_stale_permissions_privilege_and_elevation_are_denied()
    {
        var engine = new PlanPolicyEngine();
        var descriptor = AuthorizationTestSupport.Descriptor("test.read");
        var plan = AuthorizationTestSupport.ManualPlan(descriptor);
        var snapshot = Snapshot("local-user", "test.read");

        var missingPrincipal = engine.EvaluatePrerequisites(
            Request(plan, principal: "   "),
            snapshot);
        Assert.False(missingPrincipal.IsAllowed);
        Assert.Equal("principal_required", missingPrincipal.ReasonCode);
        Assert.Empty(missingPrincipal.MissingPermissions);
        Assert.Equal(1, missingPrincipal.RequiredPermissionCount);

        var invalidPrincipal = engine.EvaluatePrerequisites(
            Request(plan, principal: "bad\tprincipal"),
            snapshot);
        Assert.False(invalidPrincipal.IsAllowed);
        Assert.Equal("principal_invalid", invalidPrincipal.ReasonCode);
        Assert.Empty(invalidPrincipal.MissingPermissions);

        Assert.Equal(
            "permission_store_unavailable",
            engine.EvaluatePrerequisites(Request(plan), null).ReasonCode);
        Assert.Equal(
            "permission_store_unavailable",
            engine.EvaluatePrerequisites(
                Request(plan),
                new PermissionSnapshot(
                    AuthorizationContract.CurrentSchemaVersion,
                    "local-user",
                    [],
                    LoadSucceeded: false,
                    "store failed")).ReasonCode);
        Assert.Equal(
            "permission_store_unavailable",
            engine.EvaluatePrerequisites(Request(plan), Snapshot("other-user", "test.read")).ReasonCode);

        var elevated = engine.EvaluatePrerequisites(
            Request(
                plan,
                context: new Dictionary<string, string> { ["requestedElevation"] = "true" }),
            snapshot);
        Assert.False(elevated.IsAllowed);
        Assert.Equal("elevation_not_allowed", elevated.ReasonCode);

        var notElevated = engine.EvaluatePrerequisites(
            Request(
                plan,
                context: new Dictionary<string, string> { ["admin"] = "false" }),
            snapshot);
        Assert.True(notElevated.IsAllowed);

        var privilegedDescriptor = AuthorizationTestSupport.Descriptor(
            "test.privileged",
            permission: "system.admin");
        var privilegedPlan = AuthorizationTestSupport.ManualPlan(privilegedDescriptor);
        Assert.Equal(
            "privilege_not_allowed",
            engine.EvaluatePrerequisites(
                Request(privilegedPlan),
                Snapshot("local-user", "system.admin")).ReasonCode);

        var invalidPermissionPlan = AuthorizationTestSupport.ManualPlan(
            descriptor with { RequiredPermissions = ["Bad Permission"] });
        Assert.Equal(
            "permission_invalid",
            engine.EvaluatePrerequisites(Request(invalidPermissionPlan), snapshot).ReasonCode);
    }

    [Fact]
    public async Task Permission_service_persists_grants_rejects_unknown_and_privileged_and_revokes()
    {
        var descriptors = new[]
        {
            AuthorizationTestSupport.Descriptor("test.read"),
            AuthorizationTestSupport.Descriptor(
                "test.write",
                risk: CapabilityRiskLevel.LowImpactWrite)
        };
        var registry = AuthorizationTestSupport.CreateRegistry(descriptors);
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var databasePath = DatabasePath("permissions.db");
        var store = OpenStore(databasePath);
        var service = new PermissionService(registry, store, timeProvider: clock);

        Assert.Equal(new[] { "test.read", "test.write" }, service.GetDeclaredPermissions().ToArray());
        Assert.True(service.IsDeclaredPermission("test.read"));
        Assert.False(service.IsDeclaredPermission("system.unknown"));
        Assert.False(service.IsDeclaredPermission("Bad Permission"));

        var granted = await service.GrantAsync(" local-user ", "test.read", "tester");
        Assert.True(granted.Succeeded);
        Assert.Equal("permission_granted", granted.Code);
        Assert.NotNull(granted.Grant);
        Assert.Equal("local-user", granted.Grant!.PrincipalId);
        Assert.Equal("test.read", granted.Grant.Permission);
        Assert.Equal(clock.GetUtcNow(), granted.Grant.GrantedAtUtc);
        Assert.Equal("tester", granted.Grant.GrantedBy);

        clock.Advance(TimeSpan.FromMinutes(1));
        var refreshed = await service.GrantAsync("local-user", "test.read", "operator");
        Assert.True(refreshed.Succeeded);
        Assert.Equal(clock.GetUtcNow(), refreshed.Grant!.GrantedAtUtc);
        Assert.Equal("operator", refreshed.Grant.GrantedBy);
        Assert.Single((await service.GetPermissionsAsync("local-user")).Grants);

        Assert.True((await service.GrantAsync("local-user", "test.write")).Succeeded);
        var invalidPrincipal = await service.GrantAsync("  ", "test.read");
        Assert.False(invalidPrincipal.Succeeded);
        Assert.Equal("principal_invalid", invalidPrincipal.Code);
        var invalidPermission = await service.GrantAsync("local-user", "Bad Permission");
        Assert.False(invalidPermission.Succeeded);
        Assert.Equal("permission_invalid", invalidPermission.Code);
        var unknown = await service.GrantAsync("local-user", "system.unknown");
        Assert.False(unknown.Succeeded);
        Assert.Equal("permission_unknown", unknown.Code);
        var privileged = await service.GrantAsync("local-user", "system.admin");
        Assert.False(privileged.Succeeded);
        Assert.Equal("privilege_not_allowed", privileged.Code);
        var elevated = await service.GrantAsync("local-user", "system.uac.elevation");
        Assert.False(elevated.Succeeded);
        Assert.Equal("privilege_not_allowed", elevated.Code);

        var beforeRestart = await service.GetPermissionsAsync("local-user");
        Assert.True(beforeRestart.LoadSucceeded);
        Assert.Equal(new[] { "test.read", "test.write" }, beforeRestart.Grants.Select(g => g.Permission).ToArray());

        store.Dispose();
        var restartedStore = OpenStore(databasePath);
        var restarted = new PermissionService(registry, restartedStore, timeProvider: clock);
        var reloaded = await restarted.GetPermissionsAsync("local-user");
        Assert.True(reloaded.LoadSucceeded);
        Assert.Equal(2, reloaded.Grants.Count);
        Assert.Equal(clock.GetUtcNow(), reloaded.Grants[0].GrantedAtUtc);
        Assert.Equal("operator", reloaded.Grants[0].GrantedBy);

        var revoked = await restarted.RevokeAsync("local-user", "test.read");
        Assert.True(revoked.Succeeded);
        Assert.Equal("permission_revoked", revoked.Code);
        var afterRevoke = await restarted.GetPermissionsAsync("local-user");
        Assert.True(afterRevoke.LoadSucceeded);
        Assert.Equal(new[] { "test.write" }, afterRevoke.Grants.Select(g => g.Permission).ToArray());
        Assert.False(afterRevoke.HasPermission("test.read"));
        Assert.True(afterRevoke.HasPermission("test.write"));

        var revokedAgain = await restarted.RevokeAsync("local-user", "test.read");
        Assert.True(revokedAgain.Succeeded);
        Assert.Equal("permission_revoked", revokedAgain.Code);

        using var connection = new SqliteConnection($"Data Source={databasePath};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "PRAGMA user_version;";
        Assert.Equal(
            SqlitePermissionStore.CurrentSchemaVersion,
            Convert.ToInt64(versionCommand.ExecuteScalar(), CultureInfo.InvariantCulture));
        using var countCommand = connection.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM permission_grants;";
        Assert.Equal(1L, Convert.ToInt64(countCommand.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Permission_service_filters_unknown_and_foreign_grants_and_fails_closed_on_privileged_rows()
    {
        var registry = AuthorizationTestSupport.CreateRegistry(
            AuthorizationTestSupport.Descriptor("test.read"));
        var databasePath = DatabasePath("filtered-permissions.db");
        var store = OpenStore(databasePath);
        var service = new PermissionService(registry, store);

        Assert.True((await store.GrantAsync(new PermissionGrantRecord(
            "local-user",
            "system.unknown",
            DateTimeOffset.UtcNow,
            "test"))).Succeeded);
        Assert.True((await store.GrantAsync(new PermissionGrantRecord(
            "other-user",
            "test.read",
            DateTimeOffset.UtcNow,
            "test"))).Succeeded);

        var filtered = await service.GetPermissionsAsync("local-user");
        Assert.True(filtered.LoadSucceeded);
        Assert.Empty(filtered.Grants);
        Assert.False(filtered.HasPermission("system.unknown"));
        Assert.False(filtered.HasPermission("test.read"));

        Assert.True((await service.GrantAsync("local-user", "test.read")).Succeeded);
        var granted = await service.GetPermissionsAsync("local-user");
        Assert.Equal(new[] { "test.read" }, granted.Grants.Select(g => g.Permission).ToArray());

        ExecuteSql(
            databasePath,
            """
            INSERT INTO permission_grants (principal_id, permission, granted_at_utc, granted_by)
            VALUES ('local-user', 'system.admin', '2026-01-02T03:04:05.0000000+00:00', 'test');
            """);

        var privileged = await service.GetPermissionsAsync("local-user");
        Assert.False(privileged.LoadSucceeded);
        Assert.Empty(privileged.Grants);
        Assert.False(privileged.HasPermission("test.read"));
        Assert.Contains("denied by default", privileged.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Permission_store_fails_closed_for_corrupt_database_unsupported_schema_and_invalid_data()
    {
        var registry = AuthorizationTestSupport.CreateRegistry(
            AuthorizationTestSupport.Descriptor("test.read"));

        var corruptPath = DatabasePath("corrupt/permissions.db");
        Directory.CreateDirectory(Path.GetDirectoryName(corruptPath)!);
        await File.WriteAllTextAsync(corruptPath, "this is not a SQLite database");
        var corruptStore = OpenStore(corruptPath);
        var corruptService = new PermissionService(registry, corruptStore);

        var corruptSnapshot = await corruptService.GetPermissionsAsync("local-user");
        Assert.False(corruptSnapshot.LoadSucceeded);
        Assert.Empty(corruptSnapshot.Grants);
        Assert.False(corruptSnapshot.HasPermission("test.read"));
        var corruptGrant = await corruptService.GrantAsync("local-user", "test.read");
        Assert.False(corruptGrant.Succeeded);
        Assert.Equal("permission_store_unavailable", corruptGrant.Code);
        var corruptRevoke = await corruptService.RevokeAsync("local-user", "test.read");
        Assert.False(corruptRevoke.Succeeded);
        Assert.Equal("permission_store_unavailable", corruptRevoke.Code);

        var futurePath = DatabasePath("future-permissions.db");
        var futureInitial = OpenStore(futurePath);
        Assert.True((await futureInitial.GrantAsync(new PermissionGrantRecord(
            "local-user",
            "test.read",
            DateTimeOffset.UtcNow,
            "test"))).Succeeded);
        futureInitial.Dispose();
        ExecuteSql(futurePath, "PRAGMA user_version = 999;");
        var futureStore = OpenStore(futurePath);
        var futureService = new PermissionService(registry, futureStore);
        var futureSnapshot = await futureService.GetPermissionsAsync("local-user");
        Assert.False(futureSnapshot.LoadSucceeded);
        Assert.Empty(futureSnapshot.Grants);
        Assert.Contains("schema version", futureSnapshot.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False((await futureStore.GrantAsync(new PermissionGrantRecord(
            "local-user",
            "test.read",
            DateTimeOffset.UtcNow,
            "test"))).Succeeded);

        var invalidTimestampPath = DatabasePath("invalid-timestamp.db");
        var invalidTimestampInitial = OpenStore(invalidTimestampPath);
        Assert.True((await invalidTimestampInitial.GrantAsync(new PermissionGrantRecord(
            "local-user",
            "test.read",
            DateTimeOffset.UtcNow,
            "test"))).Succeeded);
        invalidTimestampInitial.Dispose();
        ExecuteSql(
            invalidTimestampPath,
            "UPDATE permission_grants SET granted_at_utc = 'not-a-timestamp';");
        var invalidTimestampStore = OpenStore(invalidTimestampPath);
        var invalidTimestamp = await invalidTimestampStore.LoadAsync("local-user");
        Assert.False(invalidTimestamp.LoadSucceeded);
        Assert.Empty(invalidTimestamp.Grants);
        Assert.Contains("invalid timestamp", invalidTimestamp.Message, StringComparison.OrdinalIgnoreCase);

        var invalidPermissionPath = DatabasePath("invalid-permission.db");
        var invalidPermissionInitial = OpenStore(invalidPermissionPath);
        Assert.True((await invalidPermissionInitial.GrantAsync(new PermissionGrantRecord(
            "local-user",
            "test.read",
            DateTimeOffset.UtcNow,
            "test"))).Succeeded);
        invalidPermissionInitial.Dispose();
        ExecuteSql(
            invalidPermissionPath,
            "UPDATE permission_grants SET permission = 'Bad Permission';");
        var invalidPermissionStore = OpenStore(invalidPermissionPath);
        var invalidPermission = await invalidPermissionStore.LoadAsync("local-user");
        Assert.False(invalidPermission.LoadSucceeded);
        Assert.Empty(invalidPermission.Grants);
        Assert.Contains("invalid permission", invalidPermission.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Permission_service_audits_mutations_and_isolates_activity_and_cancellation()
    {
        var registry = AuthorizationTestSupport.CreateRegistry(
            AuthorizationTestSupport.Descriptor("test.read"));
        var activity = new AuthorizationActivityRecorder();
        var store = OpenStore(DatabasePath("audited-permissions.db"));
        var service = new PermissionService(registry, store, activity);

        Assert.True((await service.GrantAsync("local-user", "test.read", "tester")).Succeeded);
        Assert.True((await service.RevokeAsync("local-user", "test.read")).Succeeded);
        Assert.False((await service.GrantAsync("local-user", "system.unknown")).Succeeded);

        var drafts = activity.Drafts;
        Assert.Equal(3, drafts.Length);
        Assert.All(drafts, draft =>
        {
            Assert.Equal("authorization", draft.Category);
            Assert.Equal("authorization.permission", draft.Action);
            Assert.Equal("local-user", draft.Metadata!["principal"]);
        });
        var grantDraft = drafts[0];
        Assert.Equal(ActivityStatus.Succeeded, grantDraft.Status);
        Assert.Equal(ActivitySeverity.Information, grantDraft.Severity);
        Assert.Equal("tester", grantDraft.Actor);
        var grantMetadata = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(grantDraft.Metadata);
        Assert.Equal("grant", grantMetadata["operation"]);
        Assert.Equal("test.read", grantMetadata["permission"]);
        Assert.Equal("permission_granted", grantMetadata["resultCode"]);
        Assert.Equal("permission grant", grantDraft.TargetSummary);

        var revokeDraft = drafts[1];
        Assert.Equal(ActivityStatus.Succeeded, revokeDraft.Status);
        var revokeMetadata = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(revokeDraft.Metadata);
        Assert.Equal("revoke", revokeMetadata["operation"]);
        Assert.Equal("permission_revoked", revokeMetadata["resultCode"]);
        Assert.Equal("permission revocation", revokeDraft.TargetSummary);

        var deniedDraft = drafts[2];
        Assert.Equal(ActivityStatus.Denied, deniedDraft.Status);
        Assert.Equal(ActivitySeverity.Warning, deniedDraft.Severity);
        var deniedMetadata = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(deniedDraft.Metadata);
        Assert.Equal("permission_unknown", deniedMetadata["resultCode"]);

        var throwingStore = OpenStore(DatabasePath("throwing-activity-permissions.db"));
        var throwingActivity = new PermissionService(
            registry,
            throwingStore,
            new ThrowingAuthorizationActivity());
        Assert.True((await throwingActivity.GrantAsync("local-user", "test.read")).Succeeded);
        Assert.True((await throwingActivity.GetPermissionsAsync("local-user")).HasPermission("test.read"));
        Assert.True((await throwingActivity.RevokeAsync("local-user", "test.read")).Succeeded);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetPermissionsAsync("local-user", cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GrantAsync("local-user", "test.read", cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RevokeAsync("local-user", "test.read", cancellation.Token));
    }

    [Fact]
    public async Task Permission_service_fails_closed_when_store_throws_or_returns_null()
    {
        var registry = AuthorizationTestSupport.CreateRegistry(
            AuthorizationTestSupport.Descriptor("test.read"));
        var throwingStore = new ThrowingPermissionStore();
        var service = new PermissionService(registry, throwingStore);

        var snapshot = await service.GetPermissionsAsync("local-user");
        Assert.False(snapshot.LoadSucceeded);
        Assert.Empty(snapshot.Grants);
        var grant = await service.GrantAsync("local-user", "test.read");
        Assert.False(grant.Succeeded);
        Assert.Equal("permission_store_failed", grant.Code);
        var revoke = await service.RevokeAsync("local-user", "test.read");
        Assert.False(revoke.Succeeded);
        Assert.Equal("permission_store_failed", revoke.Code);

        throwingStore.ThrowCancellation = true;
        var cancellationSnapshot = await service.GetPermissionsAsync("local-user");
        Assert.False(cancellationSnapshot.LoadSucceeded);
        var cancellationGrant = await service.GrantAsync("local-user", "test.read");
        Assert.False(cancellationGrant.Succeeded);
        Assert.Equal("permission_store_failed", cancellationGrant.Code);

        var nullStore = new NullPermissionStore();
        var nullService = new PermissionService(registry, nullStore);
        var nullSnapshot = await nullService.GetPermissionsAsync("local-user");
        Assert.False(nullSnapshot.LoadSucceeded);
        Assert.Empty(nullSnapshot.Grants);
        Assert.False((await nullService.GrantAsync("local-user", "test.read")).Succeeded);
    }

    [Fact]
    public void Preview_is_deterministic_and_discloses_exact_scope_risk_and_reversibility()
    {
        var registry = AuthorizationTestSupport.CreateRegistry(
            AuthorizationTestSupport.Descriptor("test.read"),
            AuthorizationTestSupport.Descriptor(
                "test.write",
                risk: CapabilityRiskLevel.LowImpactWrite));
        var plan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "read",
                "test.read",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("C:\\docs\\report.txt")))),
            new PlanStepDraft(
                "write",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("C:\\docs\\report.txt")))));
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var service = new ConfirmationService(clock);

        var preview = service.CreatePreview(plan, " local-user ");

        Assert.Equal(AuthorizationContract.CurrentSchemaVersion, preview.SchemaVersion);
        Assert.Equal(plan.PlanHash, preview.PlanHash);
        Assert.Equal("local-user", preview.PrincipalId);
        Assert.Equal(CapabilityRiskLevel.LowImpactWrite, preview.HighestRisk);
        Assert.True(preview.RequiresConfirmation);
        Assert.True(preview.IsMultiStep);
        Assert.Contains("Multi-step bulk scope", preview.ScopeSummary, StringComparison.Ordinal);
        Assert.Contains("2 steps", preview.ScopeSummary, StringComparison.Ordinal);
        Assert.Contains("Review exact operation", preview.Summary, StringComparison.Ordinal);
        Assert.Equal(2, preview.Steps.Count);
        Assert.Equal(new[] { 1, 2 }, preview.Steps.Select(step => step.ExecutionOrder).ToArray());

        var readStep = preview.Steps[0];
        Assert.Equal("read", readStep.StepId);
        Assert.Equal("test.read", readStep.CapabilityId);
        Assert.Equal(CapabilityRiskLevel.ReadOnly, readStep.Risk);
        Assert.Equal(ConfirmationReversibility.NoSideEffect, readStep.Reversibility);
        Assert.Contains("Read-only", readStep.ConsequencesSummary, StringComparison.Ordinal);
        Assert.Contains("target=C:\\docs\\report.txt", readStep.TargetSummary, StringComparison.Ordinal);
        Assert.Contains("Parameters:", readStep.ScopeSummary, StringComparison.Ordinal);

        var writeStep = preview.Steps[1];
        Assert.Equal("write", writeStep.StepId);
        Assert.False(writeStep.IsIdempotent);
        Assert.True(writeStep.RequiresConfirmation);
        Assert.Equal(ConfirmationReversibility.NotGuaranteed, writeStep.Reversibility);
        Assert.Contains("No automatic rollback is guaranteed", writeStep.ConsequencesSummary, StringComparison.Ordinal);
        Assert.Equal("Target target=C:\\docs\\report.txt", writeStep.TargetSummary);

        var repeated = service.CreatePreview(plan, "local-user");
        Assert.Equal(preview.Summary, repeated.Summary);
        Assert.Equal(preview.ScopeSummary, repeated.ScopeSummary);
        Assert.Equal(preview.Steps.ToArray(), repeated.Steps.ToArray());

        var readOnly = AuthorizationTestSupport.ManualPlan(
            AuthorizationTestSupport.Descriptor("test.read"));
        var readPreview = service.CreatePreview(readOnly, "local-user");
        Assert.False(readPreview.RequiresConfirmation);
        Assert.False(readPreview.IsMultiStep);
        Assert.Contains("Single-step scope", readPreview.ScopeSummary, StringComparison.Ordinal);
        Assert.Equal(
            ConfirmationReversibility.NoSideEffect,
            Assert.Single(readPreview.Steps).Reversibility);

        Assert.Throws<ArgumentException>(() => service.CreatePreview(plan, "   "));
        Assert.Throws<ArgumentException>(() =>
            service.CreatePreview(plan with { PlanHash = new string('0', 64) }, "local-user"));
    }

    [Fact]
    public async Task Issue_requires_exact_reviewed_preview_and_bounded_lifetime()
    {
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var activity = new AuthorizationActivityRecorder();
        var service = new ConfirmationService(clock, activity);
        var descriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var plan = AuthorizationTestSupport.ManualPlan(descriptor);
        var preview = service.CreatePreview(plan, "local-user");

        var nullPreview = await service.IssueAsync(plan, null!);
        Assert.False(nullPreview.Succeeded);
        Assert.Equal("confirmation_preview_invalid", nullPreview.Code);

        var changedPreview = preview with { Summary = "different review" };
        var mismatch = await service.IssueAsync(plan, changedPreview);
        Assert.False(mismatch.Succeeded);
        Assert.Equal("confirmation_preview_mismatch", mismatch.Code);

        var changedStepPreview = preview with
        {
            Steps = [preview.Steps[0] with { TargetSummary = "Target changed=true" }]
        };
        var stepMismatch = await service.IssueAsync(plan, changedStepPreview);
        Assert.False(stepMismatch.Succeeded);
        Assert.Equal("confirmation_preview_mismatch", stepMismatch.Code);

        var invalidPlan = await service.IssueAsync(
            plan with { PlanHash = new string('0', 64) },
            preview);
        Assert.False(invalidPlan.Succeeded);
        Assert.Equal("plan_invalid", invalidPlan.Code);

        var tooShort = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds - 1));
        Assert.False(tooShort.Succeeded);
        Assert.Equal("confirmation_lifetime_invalid", tooShort.Code);
        var tooLong = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MaxConfirmationLifetimeSeconds + 1));
        Assert.False(tooLong.Succeeded);
        Assert.Equal("confirmation_lifetime_invalid", tooLong.Code);
        Assert.Equal(0, service.ActiveTokenCount);

        var minimum = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds));
        Assert.True(minimum.Succeeded);
        Assert.Equal("confirmation_issued", minimum.Code);
        var minimumGrant = Assert.IsType<ConfirmationGrant>(minimum.Grant);
        Assert.Equal(plan.PlanHash, minimumGrant.PlanHash);
        Assert.Equal("local-user", minimumGrant.PrincipalId);
        Assert.Equal(clock.GetUtcNow(), minimumGrant.IssuedUtc);
        Assert.Equal(
            clock.GetUtcNow().AddSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds),
            minimumGrant.ExpiresUtc);
        Assert.Matches("^[A-Za-z0-9_-]{20,256}$", minimumGrant.Token);
        Assert.Equal(preview.Steps.ToArray(), minimumGrant.Preview.Steps.ToArray());

        var maximum = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MaxConfirmationLifetimeSeconds));
        Assert.True(maximum.Succeeded);
        Assert.Equal(
            clock.GetUtcNow().AddSeconds(AuthorizationContract.MaxConfirmationLifetimeSeconds),
            maximum.Grant!.ExpiresUtc);

        var defaultLifetime = await service.IssueAsync(plan, preview);
        Assert.True(defaultLifetime.Succeeded);
        Assert.Equal(
            clock.GetUtcNow().AddSeconds(AuthorizationContract.DefaultConfirmationLifetimeSeconds),
            defaultLifetime.Grant!.ExpiresUtc);
        Assert.NotEqual(minimumGrant.Token, maximum.Grant.Token);
        Assert.NotEqual(minimumGrant.Token, defaultLifetime.Grant.Token);
        Assert.Equal(3, service.ActiveTokenCount);

        var readOnlyPlan = AuthorizationTestSupport.ManualPlan(
            AuthorizationTestSupport.Descriptor("test.read"));
        var readOnlyPreview = service.CreatePreview(readOnlyPlan, "local-user");
        var notRequired = await service.IssueAsync(readOnlyPlan, readOnlyPreview);
        Assert.False(notRequired.Succeeded);
        Assert.Equal("confirmation_not_required", notRequired.Code);

        var otherPlan = AuthorizationTestSupport.ManualPlan(
            descriptor,
            parameters: AuthorizationTestSupport.Parameters(
                ("target", PlanParameterValue.FromString("other.txt"))));
        var otherPreview = service.CreatePreview(otherPlan, "local-user");
        var wrongPlanPreview = await service.IssueAsync(plan, otherPreview);
        Assert.False(wrongPlanPreview.Succeeded);
        Assert.Equal("confirmation_preview_mismatch", wrongPlanPreview.Code);

        var drafts = activity.Drafts;
        Assert.Contains(drafts, draft =>
            draft.Action == "authorization.confirmation.issue"
            && draft.Status == ActivityStatus.Succeeded
            && draft.Metadata!["planHash"] == plan.PlanHash);
        Assert.Contains(drafts, draft =>
            draft.Action == "authorization.confirmation.issue"
            && draft.Status == ActivityStatus.Denied
            && draft.Metadata!["code"] == "confirmation_preview_mismatch");
    }

    [Fact]
    public async Task Consume_denies_mismatch_expired_replay_invalid_and_preserves_valid_token()
    {
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var service = new ConfirmationService(clock);
        var descriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var plan = AuthorizationTestSupport.ManualPlan(
            descriptor,
            parameters: AuthorizationTestSupport.Parameters(
                ("target", PlanParameterValue.FromString("alpha.txt"))));
        var otherPlan = AuthorizationTestSupport.ManualPlan(
            descriptor,
            parameters: AuthorizationTestSupport.Parameters(
                ("target", PlanParameterValue.FromString("beta.txt"))));
        var preview = service.CreatePreview(plan, "local-user");
        var issue = await service.IssueAsync(plan, preview, TimeSpan.FromSeconds(60));
        Assert.True(issue.Succeeded);
        var token = issue.Grant!.Token;

        var missing = await service.ConsumeAsync(null, plan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Missing, missing.Status);
        Assert.Equal("confirmation_required", missing.Code);

        var malformed = await service.ConsumeAsync("short", plan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Invalid, malformed.Status);
        Assert.Equal("confirmation_invalid", malformed.Code);

        var unknownToken = await service.ConsumeAsync(new string('A', 43), plan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Invalid, unknownToken.Status);
        Assert.Equal("confirmation_unknown", unknownToken.Code);

        var wrongPlan = await service.ConsumeAsync(token, otherPlan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.PlanMismatch, wrongPlan.Status);
        Assert.Equal("confirmation_plan_mismatch", wrongPlan.Code);
        Assert.Equal(1, service.ActiveTokenCount);

        var wrongPrincipal = await service.ConsumeAsync(token, plan, "other-user");
        Assert.Equal(ConfirmationValidationStatus.PrincipalMismatch, wrongPrincipal.Status);
        Assert.Equal("confirmation_principal_mismatch", wrongPrincipal.Code);
        Assert.Equal(1, service.ActiveTokenCount);

        var tamperedPlan = plan with
        {
            Steps =
            [
                plan.Steps[0] with
                {
                    Parameters = AuthorizationTestSupport.Parameters(
                        ("target", PlanParameterValue.FromString("tampered.txt")))
                }
            ]
        };
        var tampered = await service.ConsumeAsync(token, tamperedPlan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Invalid, tampered.Status);
        Assert.Equal("confirmation_plan_invalid", tampered.Code);
        Assert.Equal(1, service.ActiveTokenCount);

        var valid = await service.ConsumeAsync(token, plan, "local-user");
        Assert.True(valid.IsValid);
        Assert.Equal("confirmation_valid", valid.Code);
        Assert.Equal(0, service.ActiveTokenCount);

        var replay = await service.ConsumeAsync(token, plan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Replayed, replay.Status);
        Assert.Equal("confirmation_replayed", replay.Code);

        clock.Advance(TimeSpan.FromSeconds(1));
        var expiringPreview = service.CreatePreview(otherPlan, "local-user");
        var expiringIssue = await service.IssueAsync(
            otherPlan,
            expiringPreview,
            TimeSpan.FromSeconds(30));
        Assert.True(expiringIssue.Succeeded);
        var expiringToken = expiringIssue.Grant!.Token;

        clock.Advance(TimeSpan.FromSeconds(29));
        var stillValid = await service.ConsumeAsync(
            expiringToken,
            otherPlan,
            "local-user");
        Assert.True(stillValid.IsValid);
        Assert.Equal("confirmation_valid", stillValid.Code);

        // A second 30-second grant expires at the exact boundary; the comparison
        // is inclusive (ExpiresUtc <= now), so it cannot be consumed at that instant.
        var boundaryIssue = await service.IssueAsync(
            otherPlan,
            expiringPreview,
            TimeSpan.FromSeconds(30));
        Assert.True(boundaryIssue.Succeeded);
        clock.Advance(TimeSpan.FromSeconds(30));
        var expiredAtBoundary = await service.ConsumeAsync(
            boundaryIssue.Grant!.Token,
            otherPlan,
            "local-user");
        Assert.Equal(ConfirmationValidationStatus.Expired, expiredAtBoundary.Status);
        Assert.Equal("confirmation_expired", expiredAtBoundary.Code);

        var purged = await service.PurgeExpiredAsync();
        Assert.True(purged >= 3);
        Assert.Equal(0, await service.PurgeExpiredAsync());
        Assert.Equal(0, service.ActiveTokenCount);
    }

    [Fact]
    public async Task Changed_parameters_and_bulk_step_scope_invalidate_earlier_confirmation()
    {
        var registry = AuthorizationTestSupport.CreateRegistry(
            AuthorizationTestSupport.Descriptor(
                "test.write",
                risk: CapabilityRiskLevel.LowImpactWrite));
        var plan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "first",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("alpha.txt")))),
            new PlanStepDraft(
                "second",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("beta.txt")))));
        var changedPlan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "first",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("alpha.txt")))),
            new PlanStepDraft(
                "second",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("gamma.txt")))));

        Assert.NotEqual(plan.PlanHash, changedPlan.PlanHash);
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var service = new ConfirmationService(clock);
        var preview = service.CreatePreview(plan, "local-user");
        Assert.True(preview.IsMultiStep);
        Assert.Contains("Multi-step bulk scope", preview.ScopeSummary, StringComparison.Ordinal);
        Assert.Equal(2, preview.Steps.Count);
        Assert.Contains(
            preview.Steps,
            step => step.TargetSummary.Contains("alpha.txt", StringComparison.Ordinal));
        Assert.Contains(
            preview.Steps,
            step => step.TargetSummary.Contains("beta.txt", StringComparison.Ordinal));

        var issued = await service.IssueAsync(plan, preview);
        Assert.True(issued.Succeeded);
        var token = issued.Grant!.Token;

        var changed = await service.ConsumeAsync(token, changedPlan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.PlanMismatch, changed.Status);
        Assert.Equal("confirmation_plan_mismatch", changed.Code);
        Assert.Equal(1, service.ActiveTokenCount);

        var renamedPlan = plan with
        {
            Steps =
            [
                plan.Steps[0] with { StepId = "renamed" },
                plan.Steps[1]
            ],
            PlanHash = string.Empty
        };
        renamedPlan = renamedPlan with
        {
            PlanHash = PlanCanonicalizer.ComputePlanHash(renamedPlan.SchemaVersion, renamedPlan.Steps)
        };
        var renamed = await service.ConsumeAsync(token, renamedPlan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.PlanMismatch, renamed.Status);
        Assert.Equal(1, service.ActiveTokenCount);

        var original = await service.ConsumeAsync(token, plan, "local-user");
        Assert.True(original.IsValid);
        Assert.Equal(0, service.ActiveTokenCount);
    }

    [Fact]
    public async Task Confirmation_capacity_is_bounded_and_replay_records_expire_with_purge()
    {
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var service = new ConfirmationService(clock);
        var descriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var plan = AuthorizationTestSupport.ManualPlan(descriptor);
        var preview = service.CreatePreview(plan, "local-user");

        var grants = new List<ConfirmationGrant>();
        for (var index = 0; index < AuthorizationContract.MaxActiveConfirmations; index++)
        {
            var issued = await service.IssueAsync(
                plan,
                preview,
                TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds));
            Assert.True(issued.Succeeded, issued.Message);
            grants.Add(issued.Grant!);
        }

        Assert.Equal(
            AuthorizationContract.MaxActiveConfirmations,
            grants.Select(grant => grant.Token).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(AuthorizationContract.MaxActiveConfirmations, service.ActiveTokenCount);

        var overCapacity = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds));
        Assert.False(overCapacity.Succeeded);
        Assert.Equal("confirmation_capacity_exceeded", overCapacity.Code);

        var consumed = await service.ConsumeAsync(
            grants[0].Token,
            plan,
            "local-user");
        Assert.True(consumed.IsValid);
        Assert.Equal(AuthorizationContract.MaxActiveConfirmations - 1, service.ActiveTokenCount);

        // Consumed records remain until expiry so replay is distinguishable from an
        // unknown token and still occupy capacity.
        var replay = await service.ConsumeAsync(grants[0].Token, plan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Replayed, replay.Status);
        var stillAtCapacity = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds));
        Assert.False(stillAtCapacity.Succeeded);
        Assert.Equal("confirmation_capacity_exceeded", stillAtCapacity.Code);

        clock.Advance(TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds));
        var removed = await service.PurgeExpiredAsync();
        Assert.Equal(AuthorizationContract.MaxActiveConfirmations, removed);
        Assert.Equal(0, service.ActiveTokenCount);
        var afterPurge = await service.IssueAsync(
            plan,
            preview,
            TimeSpan.FromSeconds(AuthorizationContract.MinConfirmationLifetimeSeconds));
        Assert.True(afterPurge.Succeeded);
    }

    [Fact]
    public async Task Concurrent_consume_permits_only_one_consumer_and_tokens_are_plan_isolated()
    {
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var service = new ConfirmationService(clock);
        var descriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var firstPlan = AuthorizationTestSupport.ManualPlan(
            descriptor,
            parameters: AuthorizationTestSupport.Parameters(
                ("target", PlanParameterValue.FromString("first.txt"))));
        var secondPlan = AuthorizationTestSupport.ManualPlan(
            descriptor,
            parameters: AuthorizationTestSupport.Parameters(
                ("target", PlanParameterValue.FromString("second.txt"))));

        var firstPreview = service.CreatePreview(firstPlan, "local-user");
        var firstIssue = await service.IssueAsync(firstPlan, firstPreview);
        var secondPreview = service.CreatePreview(secondPlan, "local-user");
        var secondIssue = await service.IssueAsync(secondPlan, secondPreview);
        Assert.True(firstIssue.Succeeded);
        Assert.True(secondIssue.Succeeded);

        var crossPlan = await service.ConsumeAsync(
            firstIssue.Grant!.Token,
            secondPlan,
            "local-user");
        Assert.Equal(ConfirmationValidationStatus.PlanMismatch, crossPlan.Status);
        Assert.Equal(2, service.ActiveTokenCount);

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => service.ConsumeAsync(
                firstIssue.Grant.Token,
                firstPlan,
                "local-user"))));

        Assert.Equal(1, results.Count(result => result.IsValid));
        Assert.Equal(7, results.Count(result =>
            result.Status == ConfirmationValidationStatus.Replayed));

        var secondValid = await service.ConsumeAsync(
            secondIssue.Grant!.Token,
            secondPlan,
            "local-user");
        Assert.True(secondValid.IsValid);
        Assert.Equal(0, service.ActiveTokenCount);
    }

    [Fact]
    public async Task Confirmation_activity_is_privacy_safe_and_activity_failures_do_not_alter_tokens()
    {
        const string Secret = "PRIVATE-TARGET-VALUE-987";
        const string SecretException = "CONFIRMATION-AUDIT-SECRET";
        var descriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var plan = AuthorizationTestSupport.ManualPlan(
            descriptor,
            parameters: AuthorizationTestSupport.Parameters(
                ("target", PlanParameterValue.FromString(Secret))));
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var activity = new AuthorizationActivityRecorder();
        var service = new ConfirmationService(clock, activity);
        var preview = service.CreatePreview(plan, "local-user");

        var issued = await service.IssueAsync(plan, preview);
        Assert.True(issued.Succeeded);
        var token = issued.Grant!.Token;
        Assert.True((await service.ConsumeAsync(token, plan, "local-user")).IsValid);
        var replay = await service.ConsumeAsync(token, plan, "local-user");
        Assert.Equal(ConfirmationValidationStatus.Replayed, replay.Status);

        var drafts = activity.Drafts;
        Assert.Equal(3, drafts.Length);
        Assert.All(drafts, draft =>
        {
            Assert.Equal("authorization", draft.Category);
            Assert.StartsWith("authorization.confirmation.", draft.Action, StringComparison.Ordinal);
            Assert.Equal("plan confirmation", draft.TargetSummary);
            Assert.Equal("local-user", draft.Actor);
            Assert.DoesNotContain(Secret, draft.TargetSummary ?? string.Empty, StringComparison.Ordinal);
            foreach (var value in draft.Metadata!.Values)
            {
                Assert.DoesNotContain(Secret, value, StringComparison.Ordinal);
                Assert.DoesNotContain(token, value, StringComparison.Ordinal);
            }
        });
        var issueMetadata = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(
            drafts[0].Metadata);
        Assert.Equal("confirmation_issued", issueMetadata["code"]);
        Assert.Equal("true", issueMetadata["succeeded"]);
        Assert.Equal(plan.PlanHash, issueMetadata["planHash"]);
        Assert.True(issueMetadata.ContainsKey("expiresUtc"));
        Assert.Equal("confirmation_valid", drafts[1].Metadata!["code"]);
        Assert.Equal("confirmation_replayed", drafts[2].Metadata!["code"]);
        Assert.Equal(ActivityStatus.Denied, drafts[2].Status);

        var throwing = new ConfirmationService(
            clock,
            new ThrowingAuthorizationActivity());
        var throwingPreview = throwing.CreatePreview(plan, "local-user");
        var throwingIssue = await throwing.IssueAsync(plan, throwingPreview);
        Assert.True(throwingIssue.Succeeded);
        Assert.True((await throwing.ConsumeAsync(
            throwingIssue.Grant!.Token,
            plan,
            "local-user")).IsValid);
        Assert.Equal(0, throwing.ActiveTokenCount);
        Assert.NotEqual(SecretException, throwingIssue.Code);
    }

    [Fact]
    public async Task Authorizer_enforces_live_permission_revocation_replay_and_exact_plan_binding()
    {
        const string Secret = "AUTH-PARAM-SECRET-123";
        var readDescriptor = AuthorizationTestSupport.Descriptor("test.read");
        var writeDescriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var registry = AuthorizationTestSupport.CreateRegistry(readDescriptor, writeDescriptor);
        var activity = new AuthorizationActivityRecorder();
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var permissions = new PermissionService(
            registry,
            OpenStore(DatabasePath("authorizer-permissions.db")),
            activity,
            clock);
        var confirmations = new ConfirmationService(clock, activity);
        var authorizer = new PlanAuthorizer(
            permissions,
            confirmations,
            clock,
            activity);
        var readPlan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft("read", "test.read"));
        var writePlan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "write",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString(Secret)))));
        var changedPlan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "write",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("different-target")))));

        var missingRead = await authorizer.AuthorizeAsync(Request(readPlan));
        Assert.False(missingRead.IsAllowed);
        Assert.Equal("permission_missing", missingRead.ReasonCode);
        Assert.Equal(new[] { "test.read" }, missingRead.MissingPermissions.ToArray());

        Assert.True((await permissions.GrantAsync("local-user", "test.read")).Succeeded);
        var allowedRead = await authorizer.AuthorizeAsync(Request(readPlan));
        Assert.True(allowedRead.IsAllowed);
        Assert.Equal("authorized", allowedRead.ReasonCode);

        Assert.True((await permissions.GrantAsync("local-user", "test.write")).Succeeded);
        var missingConfirmation = await authorizer.AuthorizeAsync(Request(writePlan));
        Assert.False(missingConfirmation.IsAllowed);
        Assert.Equal("confirmation_required", missingConfirmation.ReasonCode);

        var writePreview = confirmations.CreatePreview(writePlan, "local-user");
        var firstGrant = await confirmations.IssueAsync(writePlan, writePreview);
        Assert.True(firstGrant.Succeeded);
        var allowedWrite = await authorizer.AuthorizeAsync(
            Request(writePlan, token: firstGrant.Grant!.Token));
        Assert.True(allowedWrite.IsAllowed);
        Assert.Equal("authorized", allowedWrite.ReasonCode);

        var replayed = await authorizer.AuthorizeAsync(
            Request(writePlan, token: firstGrant.Grant.Token));
        Assert.False(replayed.IsAllowed);
        Assert.Equal("confirmation_replayed", replayed.ReasonCode);

        var secondGrant = await confirmations.IssueAsync(writePlan, writePreview);
        Assert.True(secondGrant.Succeeded);
        var changedResult = await authorizer.AuthorizeAsync(
            Request(changedPlan, token: secondGrant.Grant!.Token));
        Assert.False(changedResult.IsAllowed);
        Assert.Equal("confirmation_plan_mismatch", changedResult.ReasonCode);
        Assert.Equal(1, confirmations.ActiveTokenCount);

        var exactAfterMismatch = await authorizer.AuthorizeAsync(
            Request(writePlan, token: secondGrant.Grant.Token));
        Assert.True(exactAfterMismatch.IsAllowed);

        var thirdGrant = await confirmations.IssueAsync(writePlan, writePreview);
        Assert.True(thirdGrant.Succeeded);
        Assert.True((await permissions.RevokeAsync("local-user", "test.write")).Succeeded);
        var revoked = await authorizer.AuthorizeAsync(
            Request(writePlan, token: thirdGrant.Grant!.Token));
        Assert.False(revoked.IsAllowed);
        Assert.Equal("permission_missing", revoked.ReasonCode);
        Assert.Equal(new[] { "test.write" }, revoked.MissingPermissions.ToArray());
        Assert.Equal(1, confirmations.ActiveTokenCount);

        Assert.True((await permissions.GrantAsync("local-user", "test.write")).Succeeded);
        var restored = await authorizer.AuthorizeAsync(
            Request(writePlan, token: thirdGrant.Grant.Token));
        Assert.True(restored.IsAllowed);

        var auditDrafts = activity.Drafts
            .Where(draft => draft.Action == "authorization.plan.decision")
            .ToArray();
        Assert.NotEmpty(auditDrafts);
        Assert.Contains(auditDrafts, draft =>
            draft.Status == ActivityStatus.Succeeded
            && draft.Metadata!["allowed"] == "true"
            && draft.Metadata["reasonCode"] == "authorized");
        Assert.Contains(auditDrafts, draft =>
            draft.Status == ActivityStatus.Denied
            && draft.Metadata!["allowed"] == "false"
            && draft.Metadata["reasonCode"] == "confirmation_replayed");
        Assert.Contains(auditDrafts, draft =>
            draft.Metadata!["reasonCode"] == "confirmation_plan_mismatch");
        Assert.Contains(auditDrafts, draft =>
            draft.Metadata!["reasonCode"] == "permission_missing");
        Assert.All(auditDrafts, draft =>
        {
            Assert.Equal("authorization", draft.Category);
            Assert.Equal("local-user", draft.Actor);
            Assert.DoesNotContain(Secret, draft.TargetSummary ?? string.Empty, StringComparison.Ordinal);
            foreach (var value in draft.Metadata!.Values)
            {
                Assert.DoesNotContain(Secret, value, StringComparison.Ordinal);
                Assert.DoesNotContain("token", value, StringComparison.OrdinalIgnoreCase);
            }
        });
        Assert.All(activity.Drafts, draft =>
        {
            foreach (var value in draft.Metadata?.Values ?? [])
            {
                Assert.DoesNotContain(Secret, value, StringComparison.Ordinal);
                Assert.DoesNotContain(firstGrant.Grant.Token, value, StringComparison.Ordinal);
            }
        });
    }

    [Fact]
    public async Task Authorizer_denies_restricted_privileged_elevated_invalid_and_tampered_plans_by_default()
    {
        var readDescriptor = AuthorizationTestSupport.Descriptor("test.read");
        var registry = AuthorizationTestSupport.CreateRegistry(readDescriptor);
        var permissions = new PermissionService(
            registry,
            OpenStore(DatabasePath("deny-authorizer-permissions.db")));
        var confirmations = new ConfirmationService();
        var authorizer = new PlanAuthorizer(permissions, confirmations);
        Assert.True((await permissions.GrantAsync("local-user", "test.read")).Succeeded);

        var readPlan = AuthorizationTestSupport.ManualPlan(readDescriptor);
        var restrictedPlan = AuthorizationTestSupport.ManualPlan(
            readDescriptor with
            {
                Risk = CapabilityRiskLevel.Restricted,
                RequiresConfirmation = true
            });
        var restricted = await authorizer.AuthorizeAsync(Request(restrictedPlan));
        Assert.False(restricted.IsAllowed);
        Assert.Equal("risk_restricted", restricted.ReasonCode);

        var privilegedPlan = AuthorizationTestSupport.ManualPlan(
            AuthorizationTestSupport.Descriptor("test.privileged", permission: "system.admin"));
        var privileged = await authorizer.AuthorizeAsync(Request(privilegedPlan));
        Assert.False(privileged.IsAllowed);
        Assert.Equal("privilege_not_allowed", privileged.ReasonCode);

        var elevated = await authorizer.AuthorizeAsync(Request(
            readPlan,
            context: new Dictionary<string, string> { ["runAsAdministrator"] = "1" }));
        Assert.False(elevated.IsAllowed);
        Assert.Equal("elevation_not_allowed", elevated.ReasonCode);

        var missingPrincipal = await authorizer.AuthorizeAsync(Request(readPlan, principal: " "));
        Assert.False(missingPrincipal.IsAllowed);
        Assert.Equal("principal_required", missingPrincipal.ReasonCode);

        var invalidPrincipal = await authorizer.AuthorizeAsync(Request(readPlan, principal: "bad\tprincipal"));
        Assert.False(invalidPrincipal.IsAllowed);
        Assert.Equal("principal_invalid", invalidPrincipal.ReasonCode);

        var mismatchedHash = await authorizer.AuthorizeAsync(
            Request(readPlan with { PlanHash = new string('0', 64) }));
        Assert.False(mismatchedHash.IsAllowed);
        Assert.Equal("plan_hash_mismatch", mismatchedHash.ReasonCode);

        var changedDescriptor = readDescriptor with { DisplayName = "Changed definition" };
        var changedDefinition = readPlan with
        {
            Steps = [readPlan.Steps[0] with { Descriptor = changedDescriptor }]
        };
        var definitionChanged = await authorizer.AuthorizeAsync(Request(changedDefinition));
        Assert.False(definitionChanged.IsAllowed);
        Assert.Equal("plan_definition_changed", definitionChanged.ReasonCode);

        var invalidPermissionPlan = AuthorizationTestSupport.ManualPlan(
            readDescriptor with { RequiredPermissions = ["Bad Permission"] });
        var invalidPermission = await authorizer.AuthorizeAsync(Request(invalidPermissionPlan));
        Assert.False(invalidPermission.IsAllowed);
        Assert.Equal("permission_invalid", invalidPermission.ReasonCode);

        var unknownRiskPlan = AuthorizationTestSupport.ManualPlan(
            readDescriptor with
            {
                Risk = (CapabilityRiskLevel)999,
                RequiresConfirmation = false
            });
        var unknownRisk = await authorizer.AuthorizeAsync(Request(unknownRiskPlan));
        Assert.False(unknownRisk.IsAllowed);
        Assert.Equal("risk_unknown", unknownRisk.ReasonCode);
    }

    [Fact]
    public async Task Authorizer_fails_closed_on_store_and_service_exceptions_cancellation_and_audit_failure()
    {
        const string SensitiveDetail = "SENSITIVE-AUTH-EXCEPTION-DETAIL";
        var readDescriptor = AuthorizationTestSupport.Descriptor("test.read");
        var registry = AuthorizationTestSupport.CreateRegistry(readDescriptor);
        var readPlan = AuthorizationTestSupport.ManualPlan(readDescriptor);

        var corruptPath = DatabasePath("authorizer-corrupt/permissions.db");
        Directory.CreateDirectory(Path.GetDirectoryName(corruptPath)!);
        await File.WriteAllTextAsync(corruptPath, "not a sqlite database");
        var corruptAuthorizer = new PlanAuthorizer(
            new PermissionService(registry, OpenStore(corruptPath)),
            new ConfirmationService());
        var unavailable = await corruptAuthorizer.AuthorizeAsync(Request(readPlan));
        Assert.False(unavailable.IsAllowed);
        Assert.Equal("permission_store_unavailable", unavailable.ReasonCode);

        var throwingActivity = new AuthorizationActivityRecorder();
        var throwingPermissionAuthorizer = new PlanAuthorizer(
            new ThrowingPermissionService { Detail = SensitiveDetail },
            new ConfirmationService(),
            activity: throwingActivity);
        var permissionFailure = await throwingPermissionAuthorizer.AuthorizeAsync(Request(readPlan));
        Assert.False(permissionFailure.IsAllowed);
        Assert.Equal("authorization_failed", permissionFailure.ReasonCode);
        Assert.DoesNotContain(
            SensitiveDetail,
            string.Join(" ", throwingActivity.Drafts.Select(draft =>
                $"{draft.TargetSummary} {string.Join(" ", draft.Metadata?.Values ?? [])}")),
            StringComparison.Ordinal);

        var uncancelledCancellationAuthorizer = new PlanAuthorizer(
            new ThrowingPermissionService { ThrowCancellation = true },
            new ConfirmationService());
        var cancellationFailure = await uncancelledCancellationAuthorizer.AuthorizeAsync(Request(readPlan));
        Assert.False(cancellationFailure.IsAllowed);
        Assert.Equal("authorization_failed", cancellationFailure.ReasonCode);

        var countingPermissions = new ThrowingPermissionService();
        var cancelledAuthorizer = new PlanAuthorizer(
            countingPermissions,
            new ConfirmationService());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelledAuthorizer.AuthorizeAsync(Request(readPlan), cancellation.Token));
        Assert.Equal(0, countingPermissions.GetCalls);

        var writeDescriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var writeRegistry = AuthorizationTestSupport.CreateRegistry(writeDescriptor);
        var writePermissions = new PermissionService(
            writeRegistry,
            OpenStore(DatabasePath("throwing-confirmation-permissions.db")));
        Assert.True((await writePermissions.GrantAsync("local-user", "test.write")).Succeeded);
        var writePlan = AuthorizationTestSupport.ManualPlan(writeDescriptor);
        var throwingConfirmations = new ThrowingConfirmationService { Detail = SensitiveDetail };
        var confirmationAuthorizer = new PlanAuthorizer(
            writePermissions,
            throwingConfirmations);
        var confirmationFailure = await confirmationAuthorizer.AuthorizeAsync(
            Request(writePlan, token: new string('A', 43)));
        Assert.False(confirmationFailure.IsAllowed);
        Assert.Equal("authorization_failed", confirmationFailure.ReasonCode);
        Assert.Equal(1, throwingConfirmations.ConsumeCalls);

        var readPermissions = new PermissionService(
            registry,
            OpenStore(DatabasePath("throwing-audit-permissions.db")));
        Assert.True((await readPermissions.GrantAsync("local-user", "test.read")).Succeeded);
        var throwingAuditAuthorizer = new PlanAuthorizer(
            readPermissions,
            new ConfirmationService(),
            activity: new ThrowingAuthorizationActivity());
        var allowedDespiteAuditFailure = await throwingAuditAuthorizer.AuthorizeAsync(Request(readPlan));
        Assert.True(allowedDespiteAuditFailure.IsAllowed);
        Assert.Equal("authorized", allowedDespiteAuditFailure.ReasonCode);
    }

    [Fact]
    public async Task Executor_integration_requires_permissions_and_exact_confirmation_and_never_burns_token_on_denial()
    {
        var readDescriptor = AuthorizationTestSupport.Descriptor("test.read");
        var writeDescriptor = AuthorizationTestSupport.Descriptor(
            "test.write",
            risk: CapabilityRiskLevel.LowImpactWrite);
        var registry = AuthorizationTestSupport.CreateRegistry(readDescriptor, writeDescriptor);
        var activity = new AuthorizationActivityRecorder();
        var clock = new AuthorizationClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var permissions = new PermissionService(
            registry,
            OpenStore(DatabasePath("executor-integration.db")),
            activity,
            clock);
        var confirmations = new ConfirmationService(clock, activity);
        var authorizer = new PlanAuthorizer(permissions, confirmations, clock, activity);
        var readImplementation = new AuthorizationImplementation("test.read");
        var writeImplementation = new AuthorizationImplementation("test.write");
        var implementations = new CapabilityImplementationRegistry();
        implementations.Register(readImplementation);
        implementations.Register(writeImplementation);
        var executor = new PlanExecutor(registry, implementations, authorizer, activity: activity);

        var plan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "write",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("alpha.txt")))));
        var changedPlan = AuthorizationTestSupport.Validated(
            registry,
            new PlanStepDraft(
                "write",
                "test.write",
                Parameters: AuthorizationTestSupport.Parameters(
                    ("target", PlanParameterValue.FromString("beta.txt")))));

        var noPermission = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", "corr-deny-permission"));
        Assert.Equal(PlanExecutionStatus.Denied, noPermission.Status);
        Assert.Equal("permission_missing", noPermission.ErrorCode);
        Assert.Empty(noPermission.Steps);
        Assert.Equal(0, writeImplementation.Calls);

        Assert.True((await permissions.GrantAsync("local-user", "test.write")).Succeeded);
        var noConfirmation = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", "corr-deny-confirmation"));
        Assert.Equal(PlanExecutionStatus.Denied, noConfirmation.Status);
        Assert.Equal("confirmation_required", noConfirmation.ErrorCode);
        Assert.Equal(0, writeImplementation.Calls);

        var preview = confirmations.CreatePreview(plan, "local-user");
        var firstIssue = await confirmations.IssueAsync(plan, preview);
        Assert.True(firstIssue.Succeeded);
        var firstToken = firstIssue.Grant!.Token;
        var executed = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", "corr-allow", firstToken));
        Assert.Equal(PlanExecutionStatus.Succeeded, executed.Status);
        Assert.Null(executed.ErrorCode);
        Assert.Single(executed.Steps);
        Assert.True(executed.Authorization!.IsAllowed);
        Assert.Equal(1, writeImplementation.Calls);
        Assert.Equal("alpha.txt", writeImplementation.Requests[0].Parameters["target"].StringValue);

        var replay = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", "corr-replay", firstToken));
        Assert.Equal(PlanExecutionStatus.Denied, replay.Status);
        Assert.Equal("confirmation_replayed", replay.ErrorCode);
        Assert.Equal(1, writeImplementation.Calls);

        var secondIssue = await confirmations.IssueAsync(plan, preview);
        Assert.True(secondIssue.Succeeded);
        var secondToken = secondIssue.Grant!.Token;
        var changed = await executor.ExecuteAsync(
            new PlanExecutionRequest(changedPlan, "local-user", "corr-changed", secondToken));
        Assert.Equal(PlanExecutionStatus.Denied, changed.Status);
        Assert.Equal("confirmation_plan_mismatch", changed.ErrorCode);
        Assert.Equal(1, writeImplementation.Calls);

        var exactAfterChange = await executor.ExecuteAsync(
            new PlanExecutionRequest(plan, "local-user", "corr-exact", secondToken));
        Assert.Equal(PlanExecutionStatus.Succeeded, exactAfterChange.Status);
        Assert.Equal(2, writeImplementation.Calls);

        var changedPreview = confirmations.CreatePreview(changedPlan, "local-user");
        var thirdIssue = await confirmations.IssueAsync(changedPlan, changedPreview);
        Assert.True(thirdIssue.Succeeded);
        var thirdToken = thirdIssue.Grant!.Token;
        Assert.True((await permissions.RevokeAsync("local-user", "test.write")).Succeeded);
        var revoked = await executor.ExecuteAsync(
            new PlanExecutionRequest(changedPlan, "local-user", "corr-revoked", thirdToken));
        Assert.Equal(PlanExecutionStatus.Denied, revoked.Status);
        Assert.Equal("permission_missing", revoked.ErrorCode);
        Assert.Equal(2, writeImplementation.Calls);
        Assert.Equal(1, confirmations.ActiveTokenCount);

        Assert.True((await permissions.GrantAsync("local-user", "test.write")).Succeeded);
        var restored = await executor.ExecuteAsync(
            new PlanExecutionRequest(changedPlan, "local-user", "corr-restored", thirdToken));
        Assert.Equal(PlanExecutionStatus.Succeeded, restored.Status);
        Assert.Equal(3, writeImplementation.Calls);
        Assert.Equal("beta.txt", writeImplementation.Requests[2].Parameters["target"].StringValue);
        Assert.Equal(0, confirmations.ActiveTokenCount);

        var finalReplay = await executor.ExecuteAsync(
            new PlanExecutionRequest(changedPlan, "local-user", "corr-final-replay", thirdToken));
        Assert.Equal(PlanExecutionStatus.Denied, finalReplay.Status);
        Assert.Equal("confirmation_replayed", finalReplay.ErrorCode);
        Assert.Equal(3, writeImplementation.Calls);

        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "plan.authorization"
            && draft.Status == ActivityStatus.Succeeded
            && draft.Metadata!["planHash"] == plan.PlanHash);
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "authorization.plan.decision"
            && draft.Status == ActivityStatus.Succeeded
            && draft.Metadata!["reasonCode"] == "authorized");
        Assert.Contains(activity.Drafts, draft =>
            draft.Action == "authorization.plan.decision"
            && draft.Status == ActivityStatus.Denied
            && draft.Metadata!["reasonCode"] == "confirmation_replayed");
        foreach (var draft in activity.Drafts)
        {
            foreach (var value in draft.Metadata?.Values ?? [])
            {
                Assert.DoesNotContain("alpha.txt", value, StringComparison.Ordinal);
                Assert.DoesNotContain("beta.txt", value, StringComparison.Ordinal);
                Assert.DoesNotContain(firstToken, value, StringComparison.Ordinal);
            }
        }
    }

    private static PlanAuthorizationRequest Request(
        ValidatedPlan plan,
        string principal = "local-user",
        string? token = null,
        IReadOnlyDictionary<string, string>? context = null,
        string? correlationId = "corr-auth") =>
        new(plan, principal, correlationId, token, context);

    private static PermissionSnapshot Snapshot(string principal, params string[] permissions) =>
        new(
            AuthorizationContract.CurrentSchemaVersion,
            principal,
            permissions
                .Select(permission => new PermissionGrantRecord(
                    principal,
                    permission,
                    DateTimeOffset.UnixEpoch,
                    "test"))
                .ToArray(),
            LoadSucceeded: true,
            "Permission grants loaded.");

    private string DatabasePath(string relativePath) =>
        Path.Combine(_directory, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private SqlitePermissionStore OpenStore(string databasePath)
    {
        var store = new SqlitePermissionStore(databasePath);
        _stores.Add(store);
        return store;
    }

    private static void ExecuteSql(string databasePath, string sql)
    {
        using var connection = new SqliteConnection(
            $"Data Source={databasePath};Mode=ReadWrite;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private sealed class ThrowingPermissionStore : IPermissionStore
    {
        public bool ThrowCancellation { get; set; }

        public Task<PermissionSnapshot> LoadAsync(
            string principalId,
            CancellationToken cancellationToken = default) =>
            Task.FromException<PermissionSnapshot>(CreateException());

        public Task<PermissionMutationResult> GrantAsync(
            PermissionGrantRecord grant,
            CancellationToken cancellationToken = default) =>
            Task.FromException<PermissionMutationResult>(CreateException());

        public Task<PermissionMutationResult> RevokeAsync(
            string principalId,
            string permission,
            CancellationToken cancellationToken = default) =>
            Task.FromException<PermissionMutationResult>(CreateException());

        private Exception CreateException() =>
            ThrowCancellation
                ? new OperationCanceledException("store cancelled without caller cancellation")
                : new InvalidOperationException("store unavailable");
    }

    private sealed class NullPermissionStore : IPermissionStore
    {
        public Task<PermissionSnapshot> LoadAsync(
            string principalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PermissionSnapshot>(null!);

        public Task<PermissionMutationResult> GrantAsync(
            PermissionGrantRecord grant,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PermissionMutationResult>(null!);

        public Task<PermissionMutationResult> RevokeAsync(
            string principalId,
            string permission,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PermissionMutationResult>(null!);
    }

    private sealed class ThrowingPermissionService : IPermissionService
    {
        public string Detail { get; set; } = "SENSITIVE-PERMISSION-DETAIL";

        public bool ThrowCancellation { get; set; }

        public int GetCalls { get; private set; }

        public IReadOnlyList<string> GetDeclaredPermissions() => [];

        public bool IsDeclaredPermission(string permission) => false;

        public Task<PermissionSnapshot> GetPermissionsAsync(
            string principalId,
            CancellationToken cancellationToken = default)
        {
            GetCalls++;
            return Task.FromException<PermissionSnapshot>(ThrowCancellation
                ? new OperationCanceledException(Detail)
                : new InvalidOperationException(Detail));
        }

        public Task<PermissionMutationResult> GrantAsync(
            string principalId,
            string permission,
            string grantedBy = "user",
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(Detail);

        public Task<PermissionMutationResult> RevokeAsync(
            string principalId,
            string permission,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(Detail);
    }

    private sealed class ThrowingConfirmationService : IConfirmationService
    {
        public string Detail { get; set; } = "SENSITIVE-CONFIRMATION-DETAIL";

        public int ConsumeCalls { get; private set; }

        public ConfirmationPreview CreatePreview(ValidatedPlan plan, string principalId) =>
            throw new InvalidOperationException(Detail);

        public Task<ConfirmationIssueResult> IssueAsync(
            ValidatedPlan plan,
            ConfirmationPreview reviewedPreview,
            TimeSpan? lifetime = null,
            CancellationToken cancellationToken = default) =>
            Task.FromException<ConfirmationIssueResult>(new InvalidOperationException(Detail));

        public Task<ConfirmationValidationResult> ConsumeAsync(
            string? token,
            ValidatedPlan plan,
            string principalId,
            CancellationToken cancellationToken = default)
        {
            ConsumeCalls++;
            return Task.FromException<ConfirmationValidationResult>(
                new InvalidOperationException(Detail));
        }

        public Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<int>(new InvalidOperationException(Detail));
    }
}
