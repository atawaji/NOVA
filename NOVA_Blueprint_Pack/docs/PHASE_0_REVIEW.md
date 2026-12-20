# Phase 0 Review - Security, Privacy, Migration, Accessibility and Performance

Date: 2026-12-20
Scope: Phase 0 repository and technical validation. This is a design/evidence review of
the spikes and baseline architecture, not a production release review.

## Security and threat review

| Area | Phase 0 finding | Disposition / follow-up |
|---|---|---|
| NLP-to-execution separation | Spike C and architecture tests show language contracts and `NOVA.Language` have no execution-named members, no process/automation assembly references, and sessions are isolated; `InterpretationEnvelope` is not authority | Locked by tests; keep boundary when application services/UI are added (F03/F06) |
| Capability validation | Spike D rejects unknown, disabled, empty, oversized and malformed plans; parameter types, required/optional fields and length bounds validated; canonical JSON hash with explicit type tags | Adopt pattern in F05/F06; add fresh plan/registry snapshot at validation |
| Authorization | Spike D denies missing permissions/anonymous principals and rechecks at execution; capability definition change after validation rejects execution | Adopt deny-by-default policy in F07; replace mock principal set with real policy/mapping |
| Confirmation | Exact plan hash + principal binding, single-use, expiry; changed/replayed/expired confirmations denied before mutation | Adopt in F07; bind UI preview to same hash; still needs user-facing scope/reversibility wording |
| PowerShell boundary | Spike A rejects raw `rawCommand`, unapproved functions, invalid typed input, malformed JSON and module hash mismatch; stdout protocol-only; no network listener; worker killed/recycled on timeout/cancel | F08 must add constrained env/path policy, child-process/network policy, bounded pool/queue, health checks, redaction and packaged module verification. Process boundary is not a sandbox by itself |
| Persistence | Spike E uses parameterized SQL, escaped LIKE wildcards, transactional migrations, fail-closed schema/corruption rejection and verified backup/restore temp-file replacement | F27 must add lifecycle lock, restore conflict preview/consent and encryption-at-rest plan; do not claim encryption from Phase 0 |
| Audit/privacy | Spike D audit records correlation ID, action, outcome, reason code, plan hash and capability ID, and a test proves parameter content is absent; Spike E audit table schema is ready | Enforce same minimization in F26; extend redaction tests when real repositories/loggers exist |
| Supply chain / packaging | NuGet versions centrally pinned; CIE unchanged; pack hashes verified; unsigned MSIX produced | F29 must add signing, symbol packaging prerequisite, clean-VM install/update recovery and packaged worker runtime check |

**Open critical security design issues: none identified for Phase 0.** Remaining items
(F08 execution policy enforcement, F27 lifecycle/encryption, F29 signing/install) are
feature implementation deliverables explicitly carried forward, not unresolved
critical design gaps in the Phase 0 baseline.

## Privacy review

- No production user data, secrets or telemetry leave the machine during Phase 0.
- Spike D's audit and error paths were tested not to contain parameter/secrets text;
  Spike C adds no process actions; Spike E operates only on temporary directories.
- No LLM/cloud dependency was introduced; offline-first core is unchanged.
- Follow-up: F26/F28/F27 must define retention, export/deletion and redaction for real
  logs, settings and backups; avoid logging full conversation or file content.

## Migration and compatibility review

- CIE remains untouched on `net8.0`; NOVA libraries/tests use `net10.0`; WinUI spike
  targets `net10.0-windows10.0.19041.0` with self-contained Windows App SDK.
- Legacy scripts `_LEGACY/Bot.bat` and `Bot2.bat` were statically audited only; never
  executed. Their required regression tests and dispositions are recorded in
  `docs/LEGACY_BEHAVIOR_MAP.md`.
- SQLite schema v2 prototype demonstrates transactional upgrades, rollback recovery
  and fail-closed future-version handling. No user data exists yet; final formats and
  destructive-upgrade backup policy belong to F27/F28.
- Compatibility risk: broader Windows matrix (Windows 10, other Windows 11 builds,
  ARM64/x86) and packaged PowerShell runtime are unverified; support claims are
  limited accordingly (ADR-0003).

## Accessibility impact

- Phase 0 produces no user-facing NOVA UI, so no conformance claim is made.
- Spike B's minimal WinUI 3 window uses standard controls (`Button`, `TextBlock`),
  declares `AutomationProperties.Name` on the probe button and uses `TextWrapping`;
  this only confirms the toolchain can express accessible metadata.
- F01/F25 must still implement keyboard-first navigation, focus order, screen-reader
  names/states, contrast, scaling and automated accessibility checks before any UI
  acceptance claim.

## Performance measurements

All numbers are single-host 2026-12-20 measurements on Windows 10.0.26300 x64; they
are design inputs, not benchmarks or guarantees.

- PowerShell: worker costs about 1.26 s cold start and 1.8 ms warm invocation vs
  28 ms / 0.43 ms in-process; memory is comparable (about 99 MB working set vs 96 MB
  host working set). The isolated worker is selected despite latency because it gives
  real cancellation/timeout/crash isolation; F08 should pool/reuse healthy workers and
  avoid per-call cold starts.
- SQLite: prototype backup 13.7 ms, restore 11.8 ms, 32 concurrent inserts 50.1 ms on
  tiny data; WAL + busy timeout behaved correctly under the tested concurrency. No
  throughput or database-size claim is made.
- WinUI: local build/publish times are recorded in the verification log; app startup
  performance and interaction latency were not benchmarked.

## Remaining work carried into later phases

1. F01/F29: create the production shell; validate packaged PowerShell worker launch,
   signing, clean-VM install/upgrade/uninstall and broader Windows matrix.
2. F03/F04/F02: finish F03 hardening/UI exposure/live disambiguation; keep CIE
   unmodified or justify changes by ADR.
3. F05/F06/F07: turn Spike D patterns into production registry, planner and
   authorization/confirmation services with policy and UI.
4. F08: production PowerShell host with pool/queue, constrained execution, stream
   capture, output schemas and packaged modules.
5. F26/F27/F28: production persistence, audit retention, lifecycle locking, conflict
   preview and encryption-at-rest plan.
6. CI: run `.github/workflows/ci.yml` on a hosted/remote runner once a remote exists
   and compare against local `eng/verify-phase0.ps1` results.

## Review conclusion

Phase 0 gate criteria are met with evidence recorded in `PROGRESS.md`,
`docs/PHASE_0_BASELINE_REPORT.md`, the five spike implementations/tests and
ADR-0001 through ADR-0004. No unresolved critical security design issue blocks
entering Phase 1. Feature status remains unchanged: F03 is In progress and no feature
is marked Done by Phase 0 evidence alone.
