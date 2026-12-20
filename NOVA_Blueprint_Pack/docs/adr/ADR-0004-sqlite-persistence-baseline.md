# ADR-0004 - SQLite persistence baseline

Date: 2026-12-20
Status: Accepted for the Phase 0 persistence prototype baseline. Production F27/F26/F28
repositories and user-data formats remain to be implemented.
Related: `docs/DATA_AND_MEMORY.md`, `docs/SECURITY_MODEL.md`,
`plans/F27_import,_export,_backup_and_restore_implementation_plan.md`,
`docs/PHASE_0_BASELINE_REPORT.md`.

## Context

The blueprint selected SQLite for local persistence and required versioned
migrations, transaction safety, repository boundaries, backup/restore and rejection
of unsupported future schema versions. Phase 0 Spike E had to prove the chosen
libraries and patterns on `net10.0` before production data code is written.

## Evidence (measured 2026-12-20, .NET 10.0.16, Microsoft.Data.Sqlite 10.0.16 / SQLite 3.54.0)

- Harness: `spikes/NOVA.Spike.Persistence/`; tests:
  `tests/NOVA.Spike.Persistence.Tests/` (**18 passed, 0 failed**).
- Schema version 2 applied by two transactional migrations (`notes`, `audit_events`);
  WAL journal mode enabled; reopening an existing database is idempotent and keeps
  data.
- A deliberately failing migration rolled back both partial DDL and inserted rows,
  left `PRAGMA user_version` at 1 and preserved existing data; supplying the corrected
  migration then upgraded to version 2.
- Transaction rollback removed writes; commit persisted both writes.
- Future schema (`user_version = 99`) and negative versions are rejected before file
  modification (SHA-256 of the DB file unchanged in tests); corrupt files throw
  `InvalidDataException`.
- Parameterized repository CRUD, list/paging, length validation, SQL-injection text
  stored literally and `LIKE` wildcard `%`/`_` escaping passed.
- Online `BackupDatabase` snapshot captured 5 notes while the live DB continued to
  accept writes; verified restore replaced an existing closed destination and did not
  include later live mutations. Corrupt backups and future-schema backups are rejected
  before the destination is changed (destination hash unchanged).
- 4 concurrent connections x 8 inserts each added all 32 rows without loss (WAL +
  5 s busy timeout).
- Harness timings (single local run, not a performance benchmark): backup **13.709
  ms**, restore **11.815 ms**, concurrent insert phase **50.069 ms**.

## Decision

Use `Microsoft.Data.Sqlite` **10.0.16** with this baseline pattern:

1. Connection setup: pooling off, WAL journal mode, `busy_timeout = 5000 ms`,
   `foreign_keys = ON`, `synchronous = NORMAL`.
2. Schema evolution: contiguous migrations from 1, applied inside one transaction per
   upgrade batch including the `PRAGMA user_version` bump; reject zero/negative or
   future versions before modifying the file; validate migration plans at startup.
3. Repositories: parameterized commands only (`AddWithValue`/named parameters), no
   string concatenation of user input; escape `%`, `_` and `\` with an explicit
   `ESCAPE` clause for search; typed row mapping and explicit length/range validation.
4. Backup: online `BackupDatabase` into a uniquely named temp file, verify with
   `PRAGMA integrity_check`, schema version and row count, then atomically move into
   place. Restore: verify the backup fully before touching the destination, restore
   into a temp file, re-verify, atomically replace, delete stale `-wal`/`-shm`
   sidecars.
5. Recovery behavior is fail-closed: corrupt backups, unsupported schema versions and
   failed migrations never leave a partially restored or partially migrated database.

## Limitations and follow-ups

- These are spike libraries under `spikes/`, not production repositories.
- Restore requires the destination database to be closed; **F27 must own lifecycle
  locking, a restore conflict preview and explicit user consent before replacement**.
- No encryption-at-rest, key management, schema checksum or backup manifest is
  implemented. Do not claim data-at-rest protection from this spike; follow
  `docs/DATA_AND_MEMORY.md` and use vetted platform cryptography when F27/F28 add it.
- User-data schemas, retention/deletion rules, audit minimization and export formats
  remain production feature work.

## Consequences

- F27/F28/F26 can adopt the proven migration, repository, backup and restore
  patterns without re-litigating the library choice.
- Any change to connection pragmas, schema versioning or backup strategy needs tests
  reproducing the failure cases above; moving away from `Microsoft.Data.Sqlite`
  requires a new ADR.
