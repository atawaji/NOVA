# Implementation Plan — F27: Import, Export, Backup and Restore

Priority: P2
Status: Not started - Phase 0 Spike E and ADR-0004 persistence baseline are complete (`spikes/NOVA.Spike.Persistence/`); production implementation remains.
Specification: `docs/features/F27_import,_export,_backup_and_restore.md`

## Scope
User-controlled portability and recovery for settings, memories and workflows.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Define export format, schema version, backup transaction, restore preview, conflict strategy and integrity check.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Corrupt archive, incompatible version, partial restore, duplicate IDs and deletion tests.

## Acceptance gate
Restore never silently overwrites current user data.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Phase 0 Spike E evidence (2026-12-20)

- ADR: `docs/adr/ADR-0004-sqlite-persistence-baseline.md` selects `Microsoft.Data.Sqlite 10.0.16` (SQLite 3.54.0) with connection pooling off, WAL journal mode, 5 s busy timeout, foreign keys on, synchronous NORMAL, contiguous transactional `PRAGMA user_version` migrations, parameterized repositories with escaped `LIKE` wildcards, and verified online backup/restore with fail-closed schema and corruption rejection.
- Harness `spikes/NOVA.Spike.Persistence/` demonstrated schema v2 migrations, idempotent reopen, rollback of failed migration DDL and rows with `user_version` preserved and later corrected upgrade, transaction rollback/commit, future/negative schema rejection before file modification, corrupt-file rejection, parameterized CRUD/search with literal SQL-injection text and `%`/`_` wildcard escaping, online backup while live writes continued, verified restore, corrupt/future backup rejection leaving the destination untouched, and 4 workers x 8 concurrent inserts adding all 32 rows.
- Single-run harness timings: backup 13.709 ms, restore 11.815 ms, concurrency phase 50.069 ms; these are local spike measurements, not performance guarantees.
- Tests: `tests/NOVA.Spike.Persistence.Tests/` 18 passed, 0 failed.
- Spike limitations carried to F27: these are throwaway libraries under `spikes/`, not production repositories. F27 must own database lifecycle locking, restore conflict preview and explicit user consent, final export/import formats and integrity manifests, retention/deletion rules, and an encryption-at-rest plan with vetted key management. Spike E does not provide encryption at rest.
