# Implementation Plan — F26: Activity, Diagnostics and Audit

Priority: P0
Status: Done (2026-12-21)
Specification: `docs/features/F26_activity,_diagnostics_and_audit.md`

## Scope
User-visible history and privacy-aware technical diagnostics.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Define event schema, log sinks, redaction, retention, activity UI, diagnostic export preview and correlation IDs.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Secret redaction, retention, concurrent writes, corrupt log recovery and export tests.

## Acceptance gate
Every action has an auditable status without logging secrets or excessive content.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

## Implementation status (2026-12-21)
Delivered:
- `src/NOVA.Contracts/Activity/ActivityContracts.cs`: activity status/severity, event/draft/query/page, export preview/result and record result contracts.
- `src/NOVA.Core/Activity/`: `ActivityRedactor` (sensitive keys, bearer/JWT/provider tokens, key-value credentials, URI credentials, user-profile path replacement and length caps), `JsonlActivityStore` (append, retention by days/max entries, corrupt-line skip/repair, atomic rewrite, serialized concurrent writes, export), `IActivityService` and `ActivityService`.
- `src/NOVA.App/`: `ActivityPage` (status filter, refresh, export preview dialog, redacted diagnostic export) and `AppServices` auditing of shell start, navigation, settings save/reset and export.
- Settings integration: retention days, max entries and target-summary privacy toggle from F28 settings.

Evidence:
- `NOVA.Core.Tests.ActivityServiceTests`: 10 tests covering secret/metadata redaction, target-summary privacy toggle, invalid drafts, day/max-entry retention, corrupt-line skip and repair, 40 concurrent writes, query filters/truncation, export preview/export content and redaction limits.
- `ArchitectureBoundaryTests`: Core/Contracts and App/Pages contain no process/PowerShell invocation tokens.
- `eng/smoke-phase1.ps1`: isolated route smoke verified 12 `shell.start` records with no raw secrets or excessive content.

Limitations: local JSON Lines storage only; encrypted-at-rest storage, archive import/export and retention UI beyond settings are deferred to F27/F29. No remote telemetry is implemented.

