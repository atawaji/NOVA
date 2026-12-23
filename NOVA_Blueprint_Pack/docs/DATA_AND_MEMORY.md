# Data, Persistence and Memory

## Storage
SQLite is the default local database for settings, conversation metadata, approved vocabulary, workflow definitions, capability state and execution history. Use versioned migrations and repository abstractions.

## Data groups
- Preferences: theme, launch behaviour, accessibility and user-approved defaults.
- Conversation data: messages, session metadata and context summaries.
- Memory: explicit facts/preferences approved for future use, with source and timestamp.
- Vocabulary: aliases, synonyms, approved corrections and intent configuration.
- Automation: workflows, schedules, triggers and run records.
- Audit: action metadata and permission decisions, minimized for privacy.

## Memory policy
Memory is user-controlled, inspectable, editable and clearable. Distinguish transient session context from persistent memory. Never infer sensitive traits for storage. Do not store secrets, authentication tokens or full file contents as memory. Ask before saving personal preferences or durable facts unless the user has explicitly enabled a narrow memory rule.

## Data lifecycle
Provide export, backup, restore and deletion controls. Explain that clearing a conversation does not necessarily erase separately exported backups. Encrypt sensitive data at rest only where key management is sound; do not invent custom cryptography.

## Schema evolution
Use migration IDs, backups before destructive migrations, transaction-safe upgrades and downgrade/recovery documentation. Keep configuration files schema-versioned and reject unsupported future versions rather than silently corrupting them.

## Phase 0 persistence baseline (2026-12-20)
`docs/adr/ADR-0004-sqlite-persistence-baseline.md` records the Spike E baseline: `Microsoft.Data.Sqlite 10.0.16` (SQLite 3.54.0) with pooling off, WAL journal mode, 5 s busy timeout, foreign keys on, synchronous NORMAL, contiguous transactional `PRAGMA user_version` migrations, parameterized repositories with `%`/`_`/`\` LIKE escaping, and verified online backup/restore into temporary files with fail-closed rejection of future schemas and corrupt databases.

Evidence: `spikes/NOVA.Spike.Persistence/` harness passed (schema v2, rollback/commit, future/negative/corrupt rejection, literal SQL-injection text, wildcard escaping, backup/restore and 4 x 8 concurrent inserts; single-run timings backup 13.709 ms, restore 11.815 ms) and `tests/NOVA.Spike.Persistence.Tests/` ran 18 passed / 0 failed. These are spike libraries, not production repositories.

Production ownership remains with F27/F28/F26: database lifecycle locking, restore conflict preview and explicit user consent, final versioned export/import formats and integrity manifests, retention/deletion rules, and encryption-at-rest with vetted key management. Spike E does not provide encryption at rest.

## F17 vocabulary learning persistence (2026-12-22)
`NOVA.Core.Learning.VocabularyDatabase` stores learned phrases and correction evidence in a versioned SQLite database at `DataDirectory/learning/vocabulary.db` using `Microsoft.Data.Sqlite 10.0.16` (SQLite 3.54.0), WAL journal mode, foreign keys, synchronous NORMAL, 5 s busy timeout, parameterized statements and CHECK constraints on phrase/intent lengths, states, observations and confidence. Schema v1 (`PRAGMA user_version = 1`) is applied transactionally; corrupt/non-SQLite files and newer/negative schema versions are rejected fail-closed, the service clears active learning and reports `InvalidFormat`/`Failed` without throwing, and no changes are written to an unreadable database. Phrase + correction saves are atomic in one transaction; a persistence failure keeps the in-memory change only and reports `PersistenceSucceeded=false`. The database stores phrase mappings and correction evidence only; no scripts, commands or executable files are written. It is local plaintext storage (no encryption at rest, export/backup or retention UI yet; those remain F27/F29/F16 follow-ups where applicable).

## F05 capability metadata storage (2026-12-22)
The capability registry does not create or modify any store of its own. Built-in metadata is compiled into `NOVA.Core.Capabilities.BuiltInCapabilityCatalog`. Optional declarative metadata is read-only from top-level `*.json` manifests in `DataDirectory/capabilities` (default `%LOCALAPPDATA%\NOVA\capabilities`); loaded snapshots exist in memory only. Rejected manifests remain untouched on disk and are not cached across restarts. No capability implementation data, scripts or executable files are written.

## F07 permission storage and in-memory confirmations (2026-12-23)
`NOVA.Core.Authorization.SqlitePermissionStore` persists explicit permission grants in a versioned SQLite database at `DataDirectory/authorization/permissions.db` (default `%LOCALAPPDATA%\NOVA\authorization\permissions.db`; plus WAL/SHM sidecars) using `Microsoft.Data.Sqlite 10.0.16`, schema v1 (`PRAGMA user_version = 1`), WAL, foreign keys off, synchronous NORMAL, 5 s busy timeout, parameterized statements, CHECK constraints on identifier/length/actor fields and transactional mutations. It stores normalized principals, validated permission names, grant timestamps and safe actor labels only - no passwords, tokens, credentials, scripts or commands. Corrupt/non-SQLite files, unsupported/newer schema versions and invalid rows fail closed without granting permissions; the service surfaces a denial and the UI explains that permissions cannot be verified. Stored rows are re-filtered against current declared capability metadata and principal on load, so stale/unknown/privileged grants are never effective. The database is local plaintext with no encryption-at-rest, export/backup or retention UI yet; those remain F27/F29 hardening.

`ConfirmationService` stores only SHA-256 hashes of active/consumed opaque tokens in process memory (no confirmation database or file). Records are bounded (maximum 256), expire after 30-900 s (300 s default) and are purged lazily/on demand; process restart invalidates all confirmations. Previews are transient request/UI data and are never persisted or logged. No executable files are written by F07.
