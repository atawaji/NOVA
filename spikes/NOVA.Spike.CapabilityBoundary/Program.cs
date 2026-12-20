using System.Globalization;
using System.Text.Json;

namespace NOVA.Spike.CapabilityBoundary;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            var reportPath = Path.GetFullPath(GetOption(args, "--report")
                ?? Path.Combine(FindRepoRoot(), "artifacts", "phase0", "spike-d-report.json"));

            var store = new MockNoteStore();
            var registry = new CapabilityRegistry();
            registry.Register(new OsInfoCapability());
            registry.Register(new MockNoteCapability(store, TimeSpan.FromMilliseconds(250)));
            var boundary = new CapabilityBoundary(registry);

            var fullContext = new AuthorizationContext("user", new HashSet<string>(StringComparer.Ordinal)
            {
                "system.info.read",
                "mock.notes.write",
            });
            var limitedContext = new AuthorizationContext("limited-user", new HashSet<string>(StringComparer.Ordinal)
            {
                "system.info.read",
            });

            // 1. Read-only capability: validate, authorize, execute with no confirmation.
            var readPlanResult = boundary.Validate(
                new ProposedPlan(new[]
                {
                    new ProposedStep("system.info.read", new Dictionary<string, object?> { ["includeArchitecture"] = true }),
                }),
                "corr-read",
                fullContext.PrincipalId);
            var readPlan = RequirePlan(readPlanResult, "Read-only plan did not validate.");
            var readAuth = boundary.Authorize(readPlan, fullContext, "corr-read");
            Require(readAuth.Allowed, "Read-only plan was not authorized.");
            var readResult = await boundary.ExecuteAsync(readPlan, fullContext, confirmationId: null, "corr-read");
            Require(readResult.Status == BoundaryStatus.Succeeded && readResult.Outputs.Count == 1, "Read-only plan did not execute.");

            // 2. Mocked write capability: deny-by-default until exact plan confirmation.
            var writeProposal = new ProposedPlan(new[]
            {
                new ProposedStep("mock.note.write", new Dictionary<string, object?> { ["text"] = "NOVA mock note" }),
            });
            var writePlanResult = boundary.Validate(writeProposal, "corr-write", fullContext.PrincipalId);
            var writePlan = RequirePlan(writePlanResult, "Write plan did not validate.");
            var writeAuth = boundary.Authorize(writePlan, fullContext, "corr-write");
            Require(writeAuth.Allowed, "Write plan was not authorized.");

            var unconfirmed = await boundary.ExecuteAsync(writePlan, fullContext, confirmationId: null, "corr-write");
            Require(unconfirmed.Status == BoundaryStatus.Denied && unconfirmed.ErrorCode == "confirmation_required", "Write plan was not denied without confirmation.");
            Require(store.Notes.Count == 0, "Unconfirmed write mutated the mock store.");

            var confirmation = boundary.IssueConfirmation(writePlan, fullContext.PrincipalId, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "corr-write");
            var confirmed = await boundary.ExecuteAsync(writePlan, fullContext, confirmation.ConfirmationId, "corr-write");
            Require(confirmed.Status == BoundaryStatus.Succeeded && confirmed.Outputs.Count == 1, "Confirmed write plan did not execute.");
            Require(store.Notes.Count == 1 && store.Notes[0] == "NOVA mock note", "Confirmed mock write did not update the in-memory store.");

            // 3. A changed plan must not reuse confirmation issued for the original plan.
            var modifiedPlanResult = boundary.Validate(
                new ProposedPlan(new[]
                {
                    new ProposedStep("mock.note.write", new Dictionary<string, object?> { ["text"] = "NOVA changed note" }),
                }),
                "corr-modified",
                fullContext.PrincipalId);
            var modifiedPlan = RequirePlan(modifiedPlanResult, "Modified plan did not validate.");
            Require(modifiedPlan.PlanHash != writePlan.PlanHash, "Modified plan wrongly kept the same plan hash.");
            var changedResult = await boundary.ExecuteAsync(modifiedPlan, fullContext, confirmation.ConfirmationId, "corr-modified");
            Require(changedResult.Status == BoundaryStatus.Denied && changedResult.ErrorCode == "confirmation_plan_mismatch", "Confirmation matched a changed plan.");
            Require(store.Notes.Count == 1, "Rejected changed plan mutated the mock store.");

            // 4. Replay is rejected (single-use exact confirmation).
            var replay = await boundary.ExecuteAsync(writePlan, fullContext, confirmation.ConfirmationId, "corr-replay");
            Require(replay.Status == BoundaryStatus.Denied && replay.ErrorCode == "confirmation_already_used", "Used confirmation was accepted again.");

            // 5. Authorization is deny-by-default and re-checked at execution time.
            var unauthorized = boundary.Authorize(writePlan, limitedContext, "corr-auth");
            Require(!unauthorized.Allowed && unauthorized.MissingPermissions.Contains("mock.notes.write"), "Authorization did not return the missing permission.");
            var deniedExecution = await boundary.ExecuteAsync(writePlan, limitedContext, confirmationId: "unused", "corr-auth");
            Require(deniedExecution.Status == BoundaryStatus.Denied && deniedExecution.ErrorCode == "authorization_denied", "Unauthorized execution was not denied.");

            // 6. Cancellation interrupts mocked write before commit and records audit events.
            var cancelPlanResult = boundary.Validate(
                new ProposedPlan(new[]
                {
                    new ProposedStep("mock.note.write", new Dictionary<string, object?> { ["text"] = "NOVA cancelled note" }),
                }),
                "corr-cancel",
                fullContext.PrincipalId);
            var cancelPlan = RequirePlan(cancelPlanResult, "Cancellation plan did not validate.");
            var cancelConfirmation = boundary.IssueConfirmation(cancelPlan, fullContext.PrincipalId, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), "corr-cancel");
            using var cts = new CancellationTokenSource();
            cts.CancelAfter(TimeSpan.FromMilliseconds(50));
            var cancelled = await boundary.ExecuteAsync(cancelPlan, fullContext, cancelConfirmation.ConfirmationId, "corr-cancel", cts.Token);
            Require(cancelled.Status == BoundaryStatus.Cancelled && cancelled.ErrorCode == "cancelled", "Slow mock write was not cancelled.");
            Require(store.Notes.Count == 1 && !store.Notes.Contains("NOVA cancelled note"), "Cancelled write still mutated the mock store.");

            // 7. Unknown and malformed plans are rejected before authorization.
            var unknownPlan = boundary.Validate(
                new ProposedPlan(new[]
                {
                    new ProposedStep("application.launch", new Dictionary<string, object?> { ["application"] = "notepad" }),
                }),
                "corr-unknown",
                fullContext.PrincipalId);
            Require(!unknownPlan.Success && unknownPlan.Errors.Any(e => e.EndsWith("unknown_capability", StringComparison.Ordinal)),
                "Unknown proposed capability was not rejected.");
            Require(!unknownPlan.Errors.Any(e => e.Contains("notepad", StringComparison.Ordinal)),
                "Validation errors leaked parameter content.");
            var malformedPlan = boundary.Validate(
                new ProposedPlan(new[]
                {
                    new ProposedStep("mock.note.write", new Dictionary<string, object?> { ["text"] = new string('x', 101) }),
                }),
                "corr-malformed",
                fullContext.PrincipalId);
            Require(!malformedPlan.Success, "Oversized typed parameter was not rejected.");

            var auditEvents = boundary.Audit.Events;
            Require(auditEvents.Any(e => e.Action == "plan.validation" && e.Outcome == "accepted"), "Missing validation audit event.");
            Require(auditEvents.Any(e => e.Action == "plan.validation" && e.Outcome == "rejected"), "Missing rejected validation audit event.");
            Require(auditEvents.Any(e => e.Action == "plan.authorization" && e.Outcome == "denied"), "Missing denied authorization audit event.");
            Require(auditEvents.Any(e => e.Action == "confirmation.validation" && e.ReasonCode == "confirmation_required"), "Missing confirmation-required audit event.");
            Require(auditEvents.Any(e => e.Action == "confirmation.validation" && e.Outcome == "accepted"), "Missing confirmation accepted audit event.");
            Require(auditEvents.Any(e => e.Action == "execution" && e.Outcome == "cancelled"), "Missing cancellation audit event.");
            Require(auditEvents.Any(e => e.Action == "execution" && e.Outcome == "succeeded"), "Missing success audit event.");

            var serializedAudit = JsonSerializer.Serialize(auditEvents);
            Require(!serializedAudit.Contains("NOVA mock note", StringComparison.Ordinal)
                    && !serializedAudit.Contains("NOVA cancelled note", StringComparison.Ordinal),
                "Audit events leaked user parameter content.");

            var report = new Dictionary<string, object?>
            {
                ["spike"] = "D - Capability boundary proof",
                ["schemaVersion"] = 1,
                ["generatedUtc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["command"] = Environment.CommandLine,
                ["capabilities"] = registry.Descriptors.Select(d => new Dictionary<string, object?>
                {
                    ["id"] = d.Id,
                    ["version"] = d.Version,
                    ["risk"] = d.Risk.ToString(),
                    ["permissions"] = d.RequiredPermissions,
                    ["requiresConfirmation"] = d.RequiresConfirmation,
                    ["isIdempotent"] = d.IsIdempotent,
                }).ToArray(),
                ["validation"] = new Dictionary<string, object?>
                {
                    ["readOnlyPlanAccepted"] = readPlanResult.Success,
                    ["writePlanAccepted"] = writePlanResult.Success,
                    ["unknownCapabilityRejected"] = !unknownPlan.Success,
                    ["oversizedParameterRejected"] = !malformedPlan.Success,
                    ["planHashesDifferAfterParameterChange"] = modifiedPlan.PlanHash != writePlan.PlanHash,
                    ["planIsDeclarativeUntilPipelineValidates"] = true,
                },
                ["authorization"] = new Dictionary<string, object?>
                {
                    ["allowedPrincipal"] = readAuth.Allowed && writeAuth.Allowed,
                    ["deniedMissingPermission"] = !unauthorized.Allowed,
                    ["missingPermissionReturned"] = unauthorized.MissingPermissions,
                    ["executionRechecksAuthorization"] = deniedExecution.Status == BoundaryStatus.Denied,
                },
                ["confirmation"] = new Dictionary<string, object?>
                {
                    ["unconfirmedWriteDenied"] = unconfirmed.ErrorCode,
                    ["confirmedWriteSucceeded"] = confirmed.Status == BoundaryStatus.Succeeded,
                    ["changedPlanRejected"] = changedResult.ErrorCode,
                    ["replayRejected"] = replay.ErrorCode,
                    ["exactPlanHashBinding"] = true,
                    ["singleUse"] = true,
                },
                ["cancellation"] = new Dictionary<string, object?>
                {
                    ["cancelled"] = cancelled.Status == BoundaryStatus.Cancelled,
                    ["mockStoreUnchangedAfterCancel"] = store.Notes.Count == 1,
                    ["cancelledWriteDidNotCommit"] = !store.Notes.Contains("NOVA cancelled note"),
                },
                ["mockWrite"] = new Dictionary<string, object?>
                {
                    ["storeContentsAfterFlows"] = store.Notes,
                    ["writesOnlyToInMemoryStore"] = true,
                    ["realFileSystemMutated"] = false,
                },
                ["audit"] = new Dictionary<string, object?>
                {
                    ["eventCount"] = auditEvents.Count,
                    ["containsParameterContent"] = false,
                    ["actionsObserved"] = auditEvents.Select(e => $"{e.Action}:{e.Outcome}").Distinct().OrderBy(x => x).ToArray(),
                    ["events"] = auditEvents,
                },
            };

            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            }) + Environment.NewLine);

            Console.WriteLine($"Read-only: {readResult.Status}; write without confirmation: {unconfirmed.ErrorCode}");
            Console.WriteLine($"Confirmed write: {confirmed.Status}; changed plan: {changedResult.ErrorCode}; replay: {replay.ErrorCode}");
            Console.WriteLine($"Unauthorized: {deniedExecution.ErrorCode}; cancelled: {cancelled.Status}; mock notes: {store.Notes.Count}; audit events: {auditEvents.Count}");
            Console.WriteLine($"Report: {reportPath}");
            Console.WriteLine("SPIKE D PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SPIKE D FAIL: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static ValidatedPlan RequirePlan(PlanValidationResult result, string message) =>
        result.Success && result.Plan is not null ? result.Plan : throw new InvalidOperationException(message);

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

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
