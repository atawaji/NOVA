# NOVA Build Progress, Milestones & Expectations

This file is the **single source of truth for implementation progress**. Read it before
every slice and update it before finishing every slice. It tracks the build from
repository baseline to the **Program Completion Declaration**, then the separate
**Debugging Phase** milestones that end at release-candidate sign-off.

Authority order when documents disagree:
1. `NOVA_Blueprint_Pack/` (product, architecture, security, specs, plans)
2. This tracker (status, order of work, evidence)
3. `README.md` (orientation)

Source blueprint references:
- `NOVA_Blueprint_Pack/plans/MASTER_IMPLEMENTATION_ROADMAP.md` (phases 0-9 and gates)
- `NOVA_Blueprint_Pack/docs/FEATURE_CATALOG.md` (F01-F30)
- `NOVA_Blueprint_Pack/docs/features/` (feature specifications)
- `NOVA_Blueprint_Pack/plans/` (feature implementation plans and spike definitions)
- `NOVA_Blueprint_Pack/plans/DEFINITION_OF_DONE.md`
- `NOVA_Blueprint_Pack/agent/AI_BUILD_RULES.md`
- `NOVA_Blueprint_Pack/docs/DECISION_REGISTER.md` and `docs/adr/`

## How this tracker is used

**Before any slice**
1. Read this file, `AI_BUILD_RULES.md`, `README.md`, and the relevant feature spec, plan,
   and open decisions.
2. Choose the next unchecked milestone in the earliest incomplete phase (or an explicitly
   allowed dependency slice), and restate its acceptance criteria in the task notes.
3. If work must move out of roadmap order, record why in an ADR or evidence-log note.

**Before finishing any slice**
1. Run the required builds and tests and capture exact commands and outcomes.
2. Tick only milestones that have real evidence; partial work stays `In progress`.
3. Update the snapshot, feature table, affected phase checklists, and evidence log.
4. Update the relevant feature plan/spec/status, decision register/ADR, README, and, if a
   pack file changed, `PACK_INDEX.md` and `SHA256SUMS.txt` in the same commit.

**Status vocabulary**
- `Not started` - no implementation evidence yet.
- `In progress` - some deliverables exist; acceptance gate not met.
- `Done` - acceptance criteria and Definition of Done are met with evidence.
- `Blocked` - cannot progress; record the blocker and the decision/evidence needed.

**Non-negotiables (apply to every phase and debug milestone)**
- C#/.NET is the control plane; PowerShell is a first-class automation plane reached
  only through the approved NOVA host protocol. Never concatenate user text into a
  PowerShell command; never execute a command produced directly by NLP.
- CIE returns declarative interpretations/plans only and never receives OS execution
  authority. Keep CIE unmodified unless a separately approved ADR justifies a change.
- Every capability declares typed schema, permissions, risk, timeout, cancellation,
  audit fields, verification strategy, and version.
- No feature is Done because it compiles. Acceptance criteria, normal/failure/permission
  tests, privacy-safe logs, docs, recovery behaviour, and evidence must all exist.
- No raw natural-language-to-shell execution, hidden persistence, credential collection,
  silent durable memory, or undisclosed network dependency.

---

## Current snapshot

- **As of:** 2026-12-26
- **Last commit:** `7bbae65` (Add experimental whole-application interface styles) on
  `c04ecfa`, on top of `00da282`, `9a39a5e` and F09 completion `a4fe963`; earlier
  F02-F08 feature commits also await push. Hosted GitHub Actions run `51852007102` for
  `c04ecfa` completed successfully. The Phase 4 host-probe capability binding and
  cross-cutting review slice is in the working tree pending its own commit and hosted run.
- **Overall build status:** Phase 1 complete and gate **MET** (2026-12-21) with
  limitations. The shell starts reliably, all 12 phase-gate routes open plus an additive
  thirteenth Experimental route (added 2026-12-25, previews whole-application interface
  styles; see the evidence log), F01 (desktop shell and
  navigation), F02 (assistant conversation), F03 (CIE language engine integration),
  F04 (dialogue, clarification and context), F17 (vocabulary, synonyms and learning),
  F26 (activity/diagnostics/audit) and F28 (settings/configuration) are Done. Phase 2 is
  complete with gate **MET** (2026-12-22) with recorded limitations; F17 delivered
  review-gated vocabulary learning with versioned SQLite persistence. **Phase 3 is
  complete with gate MET (2026-12-23) with recorded limitations:** F05 (capability
  registry) is Done as of 2026-12-22 with built-in metadata (eight entries including the
  Phase 4 host probe), strict declarative manifest
  loading, resolution guard and a read-only Capabilities browser; F06 (planning/execution)
  is Done as of 2026-12-23 with typed plan contracts, registry-backed preflight
  validation, canonical plan hashing, a fail-closed executor
  (timeout/cancellation/progress/verification) and Console inspection; F07
  (authorization/confirmations) is Done as of 2026-12-23 with a deny-by-default policy
  engine, declared-permission validation persisted in versioned SQLite, deterministic
  exact-plan previews, single-use expiring plan/principal-bound confirmation tokens
  retained only as hashes in memory, privacy-safe audit decisions and Console
  permission/confirmation controls. **Phase 4 is complete as of 2026-12-26 with gate MET
  and recorded limitations:** F08 (PowerShell automation host) is Done as of 2026-12-24
  with a production out-of-process host, hardened worker protocol/policy, bounded
  pool/queue, circuit breaker, host-side typed output validation, privacy-safe audit and
  integrity-pinned packaged worker/probe assets; F09 (C# Windows integration layer) is
  Done as of 2026-12-24 with typed contracts, read-only system info, allowlisted
  application launch, bounded shell integration and notification adapters and
  system.info.read/application.launch registry/executor bindings. The 2026-12-26 Phase 4
  completion slice adds the harmless built-in `host.probe.echo` capability and
  `PowerShellProbeEchoCapability` bridge over the approved packaged
  `nova.host.probe`/`Get-NovaHostProbeEcho` function, composed lazily in `AppServices`
  and proven end-to-end through registry/preflight/deny-by-default permission/
  executor/output verification. Production binds `system.info.read`,
  `application.launch` and `host.probe.echo`; all other capabilities still fail closed at
  `implementation_unavailable` with 0 attempted steps.
- **Phase 0:** Complete - gate met with recorded limitations. Baseline import, CIE audit,
  `net10.0` target decision, legacy static audit, Spikes A-E, WinUI/MSIX proof, SQLite
  baseline, CI workflow/local pipeline, baseline report and review are recorded.
  Remote and `winapp` CLI (0.8.0) are now available; the first hosted CI run failed pack
  verification because Windows checkout wrote CRLF, fixed by `.gitattributes`
  `NOVA_Blueprint_Pack/** text eol=lf` (verified with a CRLF checkout simulation; hosted
  run `50841600361` for `8c1c28a` succeeded). WinUI/Spike validation remains limited to
  Windows x64 build `10.0.26300`; packaged worker launch, signing and clean-VM validation
  remain F29. Preflight repair of `fce56bd` moved the broken root WinUI template into
  `src/NOVA.App` and re-verified build/launch/MSIX (see evidence log).
- **Phases 1-9:** Phase 1 complete (F01/F26/F28 Done); Phase 2 complete (F02/F03/F04/F17
  Done, gate MET with recorded limitations); Phase 3 complete (F05/F06/F07 Done, gate
  MET with recorded limitations); Phase 4 complete (F08/F09 Done plus the approved
  PowerShell host probe capability binding and cross-cutting review, gate MET with
  recorded limitations); all later feature work is not started.
- **Program Completion Declaration:** Not started.
- **Debugging phase (D0-D9):** Not started - cannot begin until the declaration passes.

**Verified baseline (2026-12-26, Windows x64 OS 10.0.26300, SDKs 8.0.424 and 10.0.405,
target PowerShell 7.6.11):**

| Check | Result |
|---|---|
| `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` | **PASS** local full pipeline for the Phase 4 host-probe binding slice (`C:\Temp\opencode\f08-probe-verify.log`); hosted CI for the new commit pending push (earlier run `51852007102` for `c04ecfa` succeeded; F02-F09, CI-fix and UI-style commits await push) |
| `dotnet build NOVA.sln` (Debug) | 0 errors, 0 warnings in NOVA-owned projects; only 5 pre-existing CIE warnings in full builds |
| `dotnet build NOVA.sln -c Release` | 0 errors; NOVA-owned 0 warnings; 5 pre-existing CIE warnings (CS0105 x4, CS8602 x1) |
| `dotnet test NOVA.sln -c Release` | **417 passed, 0 failed** (`net10.0`): language 77, core 159 (navigation 6, settings 18, activity 10, architecture 9, language coordinator 16, conversation 15, vocabulary learning 15, capability registry 20, plan pipeline 28, authorization 22), PowerShell host 70, Windows integration 76, capability boundary 17, persistence 18 |
| `dotnet test CIE/CIE.sln` | 14 projects, **191 passed, 0 failed** (`net8.0`), CIE unchanged |
| `src/NOVA.App` route smoke (`eng/smoke-phase1.ps1`) | **13/13 routes** exited 0, wrote `window-loaded`, isolated data dir recorded 13 `shell.start` events (`C:\Temp\opencode\ui-smoke.log`) |
| `src/NOVA.App` interface-style UI (`winapp ui`, isolated data) | 20/20 runtime style transitions persisted the selected style; 10/10 style × Light/Dark launches exited 0 with `window-loaded` markers; Experimental switch notice, Settings save/reset style changes, route traversal after style swap and screenshot contrast review verified |
| `src/NOVA.App` Assistant/Capabilities/Console UI Automation checks (`winapp ui`) | F03/F04 dialogue, F02 conversation, F17 vocabulary learning and F05 Capabilities browser verified; F06 Console verified proposal inspection/preflight; F07 Console verified permission-missing denial, explicit grant persistence, confirmation-required denial, exact-plan preview/issuance, single-use token consumption (`authorized`) and `implementation_unavailable` with privacy-minimized authorization/confirmation activity |
| `src/NOVA.PowerShell` packaged host probe | live host/probe tests and the new Core-gated pipeline test invoke approved `Get-NovaHostProbeEcho` via `IPowerShellHost`/`PowerShellHost` with isolated scratch directories; approved typed echo, bounds/rejection, timeout/cancellation/crash recovery and packaged-asset hash verification covered; no real side effects |
| Pester `tests/PowerShell` | **26 passed, 0 failed** (Pester 6.3.0; 11 Spike A + 15 F08 probe/policy tests) |
| `eng/check-powershell.ps1` | **0 findings** across 12 NOVA-owned PowerShell files (PSScriptAnalyzer 1.25.0) |
| `NOVA_Blueprint_Pack/SHA256SUMS.txt` | **96 files** indexed/hashed, 0 mismatches (`eng/verify-pack.ps1`) |

**Spike measurements (local single-host 2026-12-20, not performance guarantees):**

| Spike | Result |
|---|---|
| A - PowerShell runtime | Target `pwsh 7.6.11`: in-process cold median 27.643 ms, warm 0.432 ms, p95 0.550 ms, WS 95.79 MB; worker cold median 1,264.69 ms, warm 1.796 ms, p95 2.591 ms, WS 98.8 MB, private 39.81 MB. Cancellation/timeouts 264.80-295.06 ms. ADR-0002 selects out-of-process worker default. |
| B - WinUI 3 / MSIX | Release build 0 warnings/0 errors; local launch wrote `window-loaded` and exited 0; unsigned self-contained MSIX 60,152,432 bytes. ADR-0003 narrows validated matrix to Windows x64 build `10.0.26300`. |
| C - CIE harness | 2 isolated sessions; `open notepad` -> `ReadyForPlanning` declarative proposal; clarification -> `AskForSlot` then follow-up resolves in-session; cross-session follow-up rejected; no new OS processes. |
| D - Capability boundary | Plan validation, deny-by-default authorization, exact-plan-hash single-use confirmation, cancellation and 36 audit events; no parameter content in audit; 17 tests. |
| E - SQLite | SQLite 3.54.0, schema v2 WAL migrations, rollback/commit, future/corrupt/schema rejection, escaped LIKE wildcards, backup 13.709 ms / restore 11.815 ms, 4 x 8 = 32 concurrent inserts; 18 tests. ADR-0004. |

**Completed slices / commits**
- `9648b2d` - baseline import: blueprint pack, vendored CIE, legacy scripts, git setup.
- `6816f46` - CIE baseline audit + pack index/sums refresh.
- `4583f03` - NOVA solution scaffold, `NOVA.Contracts.Language`, `NOVA.Language` CIE
  adapter, 57 tests, ADR-0001 (partial decision 1), docs/status updates.
- `01d016c` - living `PROGRESS.md` tracker with phases 0-9, F01-F30 status, Program
  Completion Declaration and debugging milestones D0-D9; workflow rules and README wired.
- `b434017` - complete legacy batch static audit (`NOVA_Blueprint_Pack/docs/LEGACY_BEHAVIOR_MAP.md`).
- Phase 0 closure slice (`a9253e0`) - Spikes A-E implementations/harnesses/tests,
  ADR-0002/0003/0004, Phase 0 baseline report/review, decision register updates, `eng/`
  verification scripts and `.github/workflows/ci.yml`; pack 96/96 verified.
- `fce56bd` - `Phase 0 Complete`: added root WinUI template scaffold, `AGENTS.md`,
  `.vscode/` and root `.gitignore` changes; root `NOVA.csproj` did not build (repo-wide
  globbing, TFM/manifest/tooling drift).
- Preflight repair slice (`2ed2bab`) - moved/repaired the WinUI scaffold into
  `src/NOVA.App`, added it to `NOVA.sln` and verification/CI, cleaned
  `Package.appxmanifest` (development identity, `Windows.Desktop`, `runFullTrust` only),
  aligned TFM/packages with ADR-0003, replaced unavailable `winapp` launch config with
  dotnet CLI/C# tasks, and recorded evidence in `PROGRESS.md`, `README.md`,
  ADR-0003/decision register/RELEASE_AND_PACKAGING (pack 96/96 re-verified).
- Phase 1 foundation slice (`d4bcb95`) - added `NOVA.Core` (`Navigation`, `Settings`,
  `Activity` services), `NOVA.Contracts` navigation/settings/activity DTOs,
  `tests/NOVA.Core.Tests` (35 tests), WinUI `ShellPage`/Dashboard/Activity/Settings/
  Placeholder pages and `AppServices` composition root; removed obsolete `MainPage`;
  added `NOVA_DATA_DIR` local isolation hook and `eng/smoke-phase1.ps1`; updated F01/F26/
  F28 specs/plans, architecture/configuration/observability/UX/test docs, README and pack
  hashes. Follow-up fixes: `.gitattributes` keeps blueprint pack LF for CI hashes
  (`d8e8f10`); F01 UI Automation accessibility walkthrough completed (keyboard
  traversal/activation for all 12 routes, accessible names, resize/pane collapse, back,
  export preview dialog, reduced-motion toggle persisted) and settings JSON no longer
  emits duplicate derived sections. F01, F26 and F28 Done; Phase 1 gate MET with recorded
  limitations.
- F03 completion slice (`3df382e`, 2026-12-21) - added
  `LanguageInteractionResult` contracts, `NOVA.Core.Language.LanguageInterpretationService`
  (serialized requests, bounded timeout, cancellation, session recycling/recovery,
  privacy-minimized `language` activity), `CieLanguageService.CreateDefault()`,
  `AppServices` language composition, `AssistantPage` (Assistant route interpretation
  preview clearly labeling proposals NOT executed), 4 configured-intent disambiguation
  tests, 9 language coordinator tests and 1 Core boundary test; UI Automation verified
  ready/clarification/follow-up/reset; updated F03 plan/spec, CIE integration,
  boundaries, observability, test strategy, README and pack hashes. F03 **Done**;
  Phase 2 gate remains NOT MET (F02/F04/F17 not started).
- F04 completion slice (2026-12-22, committed as `ed0b23f`) - added typed
  session-action/expiry/correction contracts, idle context expiry (`TimeProvider`,
  default 5 min), `AbandonPendingAsync` keeping the session usable, explicit correction
  clearing pending context before fresh interpretation, private audit events
  (`language.session.expired`, `language.session.abandon`, `language.correct`),
  validation-aware/accessible Assistant controls (`Correct request`,
  `Abandon clarification`, expiry status), 3 adapter dialogue tests, 7 coordinator
  tests, and updated F04 plan/spec, boundaries, observability, UX, test strategy,
  hybrid architecture, README and pack hashes. F04 **Done**; Phase 2 gate remains
  NOT MET (F02/F17 not started at that point).
- F02 completion slice (2026-12-22, committed as `a1133e7`) - added
  `NOVA.Contracts.Conversation` display/history/action-card/progress contracts,
  `ConversationService` + `ConversationResponseBuilder` (serialized turns over the
  F03/F04 language coordinator, bounded 200-entry in-memory session history, staged
  progress, explicit abandon/correction/reset/expiry integration, no durable storage or
  execution path), rebuilt `AssistantPage` as a text-first conversation surface with
  history, multiline composer, progress/cancellation, NOT-executed structured action
  cards and accessible live status, 15 conversation service tests + 1 contract boundary
  test, and updated F02 plan/spec, boundaries, hybrid architecture, observability, UX,
  test strategy, CIE integration, README and pack hashes. F02 **Done**; Phase 2 gate
  remained NOT MET at that point (F17 not started).
- F17 completion slice (2026-12-22, committed as `12fc608`) - added
  `NOVA.Contracts.Learning` review-state/snapshot/result contracts and adapter port,
  `NOVA.Core.Learning.VocabularyDatabase` (Microsoft.Data.Sqlite versioned schema v1,
  WAL, CHECK constraints, transactional saves, fail-closed corrupt/newer-schema
  rejection) and `VocabularyLearningService` (safe normalization, review transitions,
  duplicate/poisoning handling, approved-only recognition policy, privacy-minimized
  `learning` activity, persistence-failure fallback, cancellation/concurrency/disposal),
  `CieLanguageService` learning store mapping and approved-phrase recognition bridge
  (only for otherwise-unknown non-question/negated/past/conditional utterances; learned
  plans remain declarative and NOT executed), `InterpretationMapper` learned envelopes,
  `AppServices` composition/startup load, `AssistantPage` vocabulary learning card with
  review queue and accessible controls, 13 language learning tests, 15 vocabulary
  service tests and architecture guards, plus updated F17 plan/spec, boundaries, hybrid
  architecture, observability, UX, test strategy, CIE integration, data/memory, security,
  README and pack hashes. F17 **Done**; Phase 2 gate **MET** with recorded limitations.
- F05 completion slice (2026-12-22, working tree based on `12fc608`) - added
  `NOVA.Contracts.Capabilities` metadata/resolution/manifest contracts and
  `ICapabilityRegistry`, `NOVA.Core.Capabilities` built-in catalog (7 metadata entries),
  strict validator, declarative manifest loader (size/UTF-8/strict JSON/schema/safe IDs/
  safe implementation references/duplicate/dependency/cycle/risk-confirmation checks,
  atomic per-manifest acceptance, no raw content echoed) and thread-safe
  `CapabilityRegistry` (registered+enabled+compatible+dependencies resolution,
  immutable snapshots, serialized atomic reload, cancellation preservation,
  privacy-minimized `capabilities` activity with failure isolation), `AppServices`
  composition/startup load/reload, read-only accessible `CapabilitiesPage` mapped to the
  Capabilities route, 20 capability registry tests + capability-contract architecture
  guard, and updated F05 plan/spec, `CAPABILITY_CONTRACT.md`, boundaries, hybrid
  architecture, observability, UX, test strategy, security, data/memory, README and pack
  hashes. F05 **Done**; Phase 3 in progress, gate **NOT MET** (F06/F07 not started).
- F06 completion slice (2026-12-23, working tree based on `19520a3`) - added
  `NOVA.Contracts.Execution` plan/validation/authorization/execution/verification/progress
  contracts and proposal-mapping helpers, `NOVA.Core.Execution` canonical hashing,
  dependency resolver, registry-backed preflight validator, deny-by-default authorizer,
  declared-output verifier, implementation lookup, fail-closed executor (revalidation
  before/after authorization, all-implementations gate, ordered fail-fast steps, timeout,
  cooperative cancellation, progress isolation, typed outcomes/retry safety, privacy-safe
  audit) and `PlanPipelineService`, `AppServices.Plans` composition with deny-all/no
  implementations, read-only accessible `ConsolePage` on the Console route, 28 plan
  pipeline tests + conversation/capability execution-reference architecture guard, and
  updated F06 plan/spec, `CAPABILITY_CONTRACT.md`, `SECURITY_MODEL.md`, boundaries,
  hybrid architecture, observability, UX, test strategy, README and pack hashes. F06
  **Done** (committed as `b9871da`); Phase 3 gate remained **NOT MET** at that point
  (F07 not started).
- F07 completion slice (2026-12-23, working tree based on `b9871da`) - added
  `NOVA.Contracts.Authorization` permission/confirmation/audit contracts and service/store
  ports, `NOVA.Core.Authorization` deny-by-default `PlanPolicyEngine`, versioned SQLite
  `SqlitePermissionStore` (`DataDirectory/authorization/permissions.db`), declared-only
  `PermissionService`, deterministic exact-plan previews and single-use expiring
  hash-retained `ConfirmationService`, `PlanAuthorizer` with fresh permission loads and
  privacy-safe `authorization` audit events, `AppServices` composition of permissions,
  confirmations and production authorizer, Console permission grant/revoke and
  exact-plan review/confirmation UI, 22 authorization tests and 2 architecture guards,
  and updated F07 plan/spec, `CAPABILITY_CONTRACT.md`, `SECURITY_MODEL.md`, boundaries,
  hybrid architecture, observability, UX, test strategy, data/memory, README and pack
  hashes. F07 **Done**; Phase 3 complete, gate **MET** with recorded limitations.

**Open decisions (from `docs/DECISION_REGISTER.md`)**
1. ~~WinUI 3 / Windows App SDK support matrix~~ - **Resolved** by ADR-0001 + ADR-0003:
   NOVA libraries/tests `net10.0`; CIE `net8.0`; WinUI 3 via `Microsoft.WindowsAppSDK 2.7.2`
   on `net10.0-windows10.0.19041.0`; validated Windows x64 build `10.0.26300` only.
2. ~~PowerShell in-process SDK/runspaces vs out-of-process worker~~ - **Resolved** by
   ADR-0002: out-of-process worker is production default; in-process SDK only for trusted
   host-internal low-latency cases, never untrusted modules.
3. ~~PowerShell version and module compatibility target~~ - **Resolved** by ADR-0002:
   target PowerShell `7.6.11` / `Microsoft.PowerShell.SDK 7.6.11`; 7.7.1 passed the spike
   worker but its SDK line targets `net11.0`, so moving needs a new ADR.
4. ~~MSIX packaging of the chosen PowerShell runtime~~ - **Resolved in principle** by
   ADR-0003: self-contained WinUI 3 MSIX proven; worker scripts/modules ship as
   integrity-verified assets with a bundled or checked pinned runtime. End-to-end packaged
   worker launch, signing and clean-VM install/update remain F29 validation.
5. ~~Minimum Windows 10 edition/build, if retained~~ - **Resolved** by ADR-0003: Windows 10
   support is not promised; manifest floor `10.0.17763.0` is metadata; only Windows x64
   build `10.0.26300` is validated.
6. Plugin isolation boundary and trust model (F23, Phase 9).
7. Voice provider and offline speech quality (F20, Phase 8).
8. Whether CLI ships in the consumer build or stays a developer tool (F22, Phase 7).

**Early-order note:** the first F03 adapter slice was built during Phase 0 discovery
before Phase 0 and Phase 2 gates passed. It was bounded to contracts, mapper, adapter and
tests; it did not pass the Phase 2 gate. F03 was completed in Phase 2 on 2026-12-21 with
application coordination, Assistant UI exposure, deterministic disambiguation tests and
hardening evidence. F04 was completed in Phase 2 on 2026-12-22 with idle expiry,
explicit abandon/correction, validation-aware accessible presentation and tests. F02
was completed in Phase 2 on 2026-12-22 with the conversation service, bounded in-memory
session history, composer/progress/cancellation UI and NOT-executed structured action
cards. F17 was completed in Phase 2 on 2026-12-22 with review-gated vocabulary learning,
versioned SQLite persistence, approved-phrase recognition bridge, Assistant review-queue
UI and tests; the Phase 2 gate is **MET** with recorded limitations. F05 was completed in
Phase 3 on 2026-12-22 with a metadata-only capability contract, built-in catalog, strict
declarative manifest loader, resolution guard, read-only Capabilities browser and tests.
F06 was completed in Phase 3 on 2026-12-23 with typed plan contracts, registry-backed
preflight validation, canonical plan hashing, a fail-closed executor (timeout,
cancellation, progress and verification) and Console inspection. F07 was completed in
Phase 3 on 2026-12-23 with deny-by-default policy/permission enforcement, versioned
SQLite explicit grants, exact-plan single-use expiring confirmation tokens,
privacy-safe authorization audit records and Console permission/confirmation controls;
the Phase 3 gate is **MET** with recorded limitations. F08 was completed on 2026-12-24
with the production out-of-process PowerShell automation host and hardened worker/policy
assets; F09 was completed on 2026-12-24 with typed Windows integration contracts/adapters,
OS capability detection and `system.info.read`/`application.launch` registry/executor
bindings. Phase 4 was completed on 2026-12-26 with the harmless built-in
`host.probe.echo` capability bound through `PowerShellProbeEchoCapability` to the approved
packaged `nova.host.probe` / `Get-NovaHostProbeEcho` function, composed lazily in
`AppServices` and proven end-to-end through the registry/preflight/deny-by-default
permission/executor/output-verification path, together with the Phase 4 cross-cutting
review record; the Phase 4 gate is **MET** with recorded limitations.

---

## Phase overview

| Phase | Name | Features | Status | Gate summary |
|---|---|---|---|---|
| 0 | Repository and technical validation | spikes A-E, legacy audit, CI | **Complete** (2026-12-20) | Clean reproducible build, hybrid boundary proven, no unresolved critical security design; gate met with recorded limitations (hosted CI unrun, validated matrix Windows build 10.0.26300 x64 only, F29 packaging follow-up) |
| 1 | Application foundation | F01, F26, F28 | **Complete** (2026-12-21) | Desktop shell starts, all 12 routes work, logs are privacy-safe, settings validate and recover last-known-good; gate met with recorded limitations |
| 2 | Language and conversation | F02, F03, F04, F17 | **Complete** (2026-12-22) | Deterministic interpretation and isolated sessions; conversation surface separates text replies from NOT-executed proposals; clarification/context/correction flows; review-gated vocabulary learning with versioned SQLite persistence; no execution path from NLP alone; gate met with recorded limitations |
| 3 | Capability and security core | F05, F06, F07 | **Complete** (2026-12-23) | F05 metadata-only registry resolves only registered/enabled/compatible capabilities; F06 preflight validates declarative plans and the fail-closed executor enforces ordered steps, timeout/cancellation, verification and typed outcomes; F07 enforces deny-by-default permissions, declared-only explicit grants, risk-based exact-plan single-use expiring confirmations and privacy-safe audit decisions; gate met with recorded limitations (no bound implementations at Phase 3 completion; F09 later bound two Windows capabilities) |
| 4 | Hybrid execution and Windows foundation | F08, F09 | **Complete** (2026-12-26) | Approved PowerShell function (`host.probe.echo` -> packaged `Get-NovaHostProbeEcho`) runs end-to-end through registry/preflight/permission/executor/output verification and deny-by-default authorization; arbitrary command input rejected; crash/timeout tests pass. F08 host delivered and tested; F09 Windows adapters route `system.info.read`/`application.launch`; cross-cutting review recorded; gate met with recorded limitations |
| 5 | First useful capabilities | F10, F11, F12, F13, F14 | Not started | User-visible value with permission and audit controls |
| 6 | Personalization and UX depth | F15, F16, F24, F25, F30 | Not started | User can inspect/edit/clear stored data and operate all core flows accessibly |
| 7 | Automation | F18, F19, F21, F22 | Not started | Workflow permissions rechecked each run; schedules visible and cancellable |
| 8 | Voice and portability | F20, F27, F29 | Not started | Consent/privacy validated; install/update/recovery tested in clean VM |
| 9 | Extensions | F23 | Not started | Threat model and isolation assessment approved before third-party code enabled |
| - | **Program Completion Declaration** | all F01-F30 | Not started | Program declared complete and ready for debugging |
| D0-D9 | **Debugging Phase** | release candidate | Not started | Defects resolved, regression suite green, release candidate signed off |

Dependencies may shift only with an approved ADR; never silently skip a gate.

---

## Feature tracker

Every feature starts `Not started` unless listed below. Status changes require evidence.
Spec: `NOVA_Blueprint_Pack/docs/features/`; plan: `NOVA_Blueprint_Pack/plans/`.

| ID | Feature | Priority | Phase | Status | Current evidence / notes |
|---|---|---|---|---:|---|
| F01 | Desktop shell and navigation | P0 | 1 | **Done** | Phase 1 slice: `RouteRegistry`/`NavigationService` (12 routes, bounded history/back), `ShellPage` NavigationView/back/frame, Dashboard/Activity/Settings pages, placeholders, `AppServices`; 6 navigation tests, 3 architecture boundary tests, `eng/smoke-phase1.ps1` 12/12 routes exit 0/marker/12 `shell.start` records; `winapp ui` UI Automation walkthrough verified keyboard Tab/arrow/Enter traversal and activation for all 12 routes, accessible names for nav/controls/cards, back navigation, export preview dialog, resize 900x600/520x500 with compact pane and keyboard toggle, and reduced-motion preference toggle saved to settings; 2026-12-25 additive slice: Experimental route added as the 13th route with whole-application interface-style tokens, live `ThemeManager` token dictionary swap plus shell rebuild, validated `appearance.interfaceStyle`, Settings/Experimental pickers, `NavigationServiceTests` count 13, route smoke 13/13 with 13 `shell.start` records, 20/20 runtime transitions persisted, 10/10 Fluent/Neumorphism/Glassmorphism/Cyber/MinimalModern × Light/Dark launches exit 0 with window-loaded markers, `winapp ui` verified style-applied notice, route traversal after swap and Settings save/reset, and captured screenshots reviewed for contrast in all 10 style/theme combinations |
| F02 | Assistant conversation | P0 | 2 | **Done** | `NOVA.Contracts.Conversation` entry kinds/action cards/snapshots/progress; `ConversationService` + `ConversationResponseBuilder` over F03/F04 coordinator (serialized turns, bounded 200-entry in-memory session history, staged progress, cancellation/abandon/correction/expiry/reset recovery, privacy-safe); rebuilt `AssistantPage` text-first history/composer/progress surface with structured NOT-executed action cards; 15 conversation tests + contract boundary test (167 total NOVA tests); UI Automation verified empty-input, clarification text reply, proposal card, abandon, correction, reset and history across route navigation; CIE unmodified |
| F03 | CIE language engine integration | P0 | 2 | **Done** | Contracts + adapter + mapper + 61 language tests (`4583f03` + `3df382e`); `LanguageInterpretationService` timeout/cancellation/session recovery/privacy-safe activity; `AssistantPage` interpretation preview (proposals labeled NOT executed); deterministic configured-intent disambiguation end-to-end; UI Automation verified ready/clarification/follow-up/reset; architecture boundaries keep CIE/process/PowerShell out of Core/Contracts/views; CIE unmodified (191 tests) |
| F04 | Dialogue, clarification and context | P0 | 2 | **Done** | Idle context expiry (default 5 min via `TimeProvider`), explicit abandon preserving session and explicit correction clearing pending context; validation-aware accessible Assistant controls in `AssistantPage`; `language.session.expired`/`language.session.abandon`/`language.correct` privacy-safe audits; 3 new adapter dialogue tests + 7 new coordinator tests (151 total NOVA tests); UI Automation verified abandon/fresh request, invalid-slot re-ask, correction, reset; proposals never execute; CIE unmodified |
| F05 | Capability registry | P0 | 3 | **Done** | `NOVA.Contracts.Capabilities` metadata/resolution/manifest contracts + `ICapabilityRegistry` (no execution members); `NOVA.Core.Capabilities` 8-entry built-in catalog (including the Phase 4 harmless `host.probe.echo` diagnostic), strict validator (bounds, identifiers/permissions, safe logical implementation references, confirmation for non-read-only, `Restricted` disabled), manifest loader from `DataDirectory/capabilities` (strict UTF-8/JSON schema 1, size/count caps, duplicate/dependency/cycle rejection, per-manifest atomic acceptance, no raw content echoed), `CapabilityRegistry` (only registered+enabled+compatible+dependency-available resolve; immutable snapshots; serialized atomic reload/cancellation; privacy-minimized `capabilities` activity with failure isolation); `CapabilitiesPage` read-only browser with filter/reload/diagnostics/metadata-only cards; 20 registry tests + architecture guard (216 total NOVA tests); UI Automation verified valid manifest acceptance, malicious manifest rejection diagnostics, filter and reload; CIE unmodified |
| F06 | Planning and execution pipeline | P0 | 3 | **Done** | `NOVA.Contracts.Execution` typed plan/value/validation/validated-plan/authorization/execution/verification/progress contracts + `IPlanAuthorizer`/`IPlanStepVerifier`/`ICapabilityImplementation` ports and untrusted language/conversation mappings; `NOVA.Core.Execution` registry-backed preflight (schema/step/parameter/capability/dependency/cycle checks without raw-value echo), stable dependency order, tagged canonical SHA-256 plan/definition hashes, fail-closed executor (revalidation before/after authorization, all-implementations gate, ordered fail-fast steps, descriptor timeout, cooperative cancellation, progress/activity isolation, typed statuses/retry safety, verification failure hides outputs), `DenyAllPlanAuthorizer` (`authorization_policy_unavailable`), `PlanPipelineService`; `ConsolePage` read-only proposal/preflight/gate inspection; 28 plan pipeline tests + execution-boundary architecture guard (245 total NOVA tests); UI Automation verified preflight pass and default-deny gate with privacy-safe activity; CIE unmodified |
| F07 | Authorization and confirmations | P0 | 3 | **Done** | `NOVA.Contracts.Authorization` permission/confirmation/audit contracts + store/service/authorizer ports (no execution members); `NOVA.Core.Authorization` deny-by-default `PlanPolicyEngine` (tampered/restricted/unknown/privileged/elevated/invalid/missing-permission/missing-confirmation denial), versioned SQLite `SqlitePermissionStore` at `DataDirectory/authorization/permissions.db` (WAL, CHECK constraints, parameterized, corrupt/unsupported fail-closed), declared-only non-privileged `PermissionService`, deterministic exact-plan previews, `ConfirmationService` (opaque 32-byte tokens, only SHA-256 hashes in memory, 30-900 s lifetime/default 300 s, atomic single-use consume, separate replay/expired/mismatch/invalid outcomes, bounded capacity/purge, no token logging), `PlanAuthorizer` (fresh permission load, prerequisites before token consumption, fail-closed exceptions, privacy-safe `authorization` activity) and `AuthorizationSyntax`; `AppServices` composes `Permissions`/`Confirmations`/production-authorizer `Plans` with empty implementation registry; `ConsolePage` grant/revoke controls and exact-plan review/issuance/one-chance gate token handling; 22 authorization tests + 2 architecture guards (269 total NOVA tests); UI Automation verified permission-missing denial, grant persistence, confirmation-required denial, exact-plan preview/issuance, single-use token consumption (`authorized`) and `implementation_unavailable` with 0 attempted steps; CIE unmodified |
| F08 | PowerShell automation host | P0 | 4 | **Done** | `NOVA.Contracts.Automation` schema v1 constants/typed request/result/health/circuit contracts + `IPowerShellHost`/audit sink (no raw command field); `NOVA.PowerShell` `PowerShellHost` (bounded options, integrity-pinned module catalog/manifest/script policy + pinned worker hash, owned scratch dir, out-of-process `pwsh` worker pool/queue, timeout/cancellation/crash recycle, circuit breaker/health, host-side typed output validation, redaction, privacy-safe `powershell.invocation` audit); worker `NovaPowerShellWorker.ps1` (strict 65,536-byte JSON lines on stdin/stdout, hash/export/allowlist checks, typed binding, constrained environment/CWD, global child-process/network/script/filesystem/system-change policy blocks, fixed safe warning/error redaction); packaged `NovaHostProbe` review module and worker assets hash-pinned and copied to app output/publish; 2026-12-26 adds the `PowerShellProbeEchoCapability` bridge (`host.probe.echo` v1.0.0 over approved `nova.host.probe`/`Get-NovaHostProbeEcho`) with lazy owned-host creation, typed request/output validation, safe failure/uncertainty mapping and disposal, registered in `AppServices` (8th built-in metadata entry) and released on window close; 70 xUnit host/bridge/pipeline/boundary tests + 15 Pester probe/policy tests (26 Pester total), 417 NOVA tests total; full pipeline PASS, PSScriptAnalyzer 0 findings across 12 files, publish assets verified. Limitations: worker FullLanguage defense-in-depth (not sandbox, runs as user, stdin/stdout only); only `host.probe.echo` is PowerShell-backed, other capabilities remain fail-closed at `implementation_unavailable`; no CLI (F22); signing/packaged-runtime/clean-VM validation deferred F29 |
| F09 | C# Windows integration layer | P0 | 4 | **Done** | `NOVA.Contracts.Windows` schema v1 bounds/error codes/`WindowsAdapterOutcome`/typed request-result DTOs/OS capability report/adapter ports (no raw command-line fields); `NOVA.Windows` (`net10.0-windows10.0.19041.0`, min `10.0.17763.0`, references only `NOVA.Contracts`) read-only system info, allowlisted application catalog/lifecycle (`notepad`/`calculator`/`paint`/`explorer`, existing absolute `.exe`, no args/shell), bounded known-folder shell integration (existing directories inside known folders), escaped local notification adapter, OS capability detection (`unsupported_platform`/`unsupported_os_version`/`unsupported_architecture`/`api_unavailable`), outcome mapper and `system.info.read`/`application.launch` capability bridges; `AppServices` exposes detector/adapters/catalog and registers those two implementations plus the lazily created F08 `host.probe.echo` bridge while authorization/confirmation/executor gates remain deny-by-default and all other built-ins remain unbound and fail closed at `implementation_unavailable`; 76 xUnit tests across contracts, detection, adapters (injected fakes/temp dirs), bridges, pipeline integration (permission denied, confirmation, cancellation, unbound fail-closed, privacy) and architecture boundaries; full pipeline PASS, NOVA tests 417 total (after 2026-12-26 probe slice). Limitations: validated local Windows x64 `10.0.26300` only (no disposable VM/matrix); real side effects not executed; shell/notifications not yet bound capabilities; only harmless `host.probe.echo` is PowerShell-backed; F29 packaging/signing/clean-VM remain |
| F10 | Application launcher and catalog | P1 | 5 | Not started | - |
| F11 | Filesystem intelligence | P1 | 5 | Not started | - |
| F12 | System monitoring dashboard | P1 | 5 | Not started | - |
| F13 | Process management | P1 | 5 | Not started | - |
| F14 | Mathematics and calculator | P1 | 5 | Not started | - |
| F15 | User profile and preferences | P1 | 6 | Not started | - |
| F16 | Conversation and persistent memory | P1 | 6 | Not started | - |
| F17 | Vocabulary, synonyms and learning | P1 | 2 | **Done** | `NOVA.Contracts.Learning` review states/snapshot v1/results/adapter port; `VocabularyDatabase` versioned SQLite at `DataDirectory/learning/vocabulary.db` (WAL, CHECK constraints, transactional save, fail-closed corrupt/newer-schema rejection); `VocabularyLearningService` normalization, Suggested/Observed/Approved/Rejected transitions, no auto-approval, changed-mapping demotion, rejection/forget, privacy-minimized `learning` activity, persistence-failure fallback; `CieLanguageService` learning store mapping + approved-phrase bridge for otherwise-unknown non-question/negated/past/conditional utterances (deals declarative NOT-executed plans or text-only clarification; never overrides existing interpretations); `AssistantPage` learning card/review queue/accessible controls; 13 language + 15 core vocabulary tests + architecture guards (195 total NOVA tests); UI Automation verified inert suggestion, approve/recognize, reject/forget, learn last correction, invalid input, restart persistence and corrupt-database fail-closed; CIE unmodified |
| F18 | Workflow automation | P2 | 7 | Not started | - |
| F19 | Scheduler and triggers | P2 | 7 | Not started | - |
| F20 | Voice input and speech output | P2 | 8 | Not started | - |
| F21 | Notifications and reminders | P2 | 7 | Not started | - |
| F22 | Console and CLI | P2 | 7 | Not started | - |
| F23 | Plugin and extension system | P3 | 9 | Not started | - |
| F24 | Personality and presentation | P2 | 6 | Not started | - |
| F25 | Theme, accessibility and layout | P1 | 6 | Not started | - |
| F26 | Activity, diagnostics and audit | P0 | 1 | **Done** | Phase 1 slice: `ActivityContracts`, `ActivityRedactor`, `JsonlActivityStore`, `ActivityService`, `ActivityPage`, `AppServices` audit records; 10 activity tests cover redaction, retention, concurrent writes, corrupt-line recovery, query/filter and export preview/export; route smoke verified 12 `shell.start` records; privacy-safe JSONL under `%LOCALAPPDATA%\NOVA\activity.jsonl` |
| F27 | Import, export, backup and restore | P2 | 8 | Not started | - |
| F28 | Settings and configuration | P0 | 1 | **Done** | Phase 1 slice: settings contracts, `SettingsValidator`, atomic `SettingsService` with last-known-good fallback, schema/future rejection, concurrent `UpdateAsync`, reset, mandatory security-policy constants, typed `SettingsPage`; 16 settings tests cover invalid config, future schema, concurrent updates, security controls and rollback; schema v1 baseline (future layers/import-export deferred) |
| F29 | Update and packaging | P2 | 8 | Not started | Preflight `src/NOVA.App` MSIX publish verified (unsigned 60,226,900 bytes); signing, symbol packaging, clean-VM install/upgrade/rollback, packaged worker and support matrix remain |
| F30 | Help, onboarding and capability discovery | P1 | 6 | Not started | - |

**Feature total:** 30 - Done 12 (F01, F02, F03, F04, F05, F06, F07, F08, F09, F17, F26, F28), In progress 0, Not started 18.

---

## Cross-cutting expectations for every phase / feature

Every slice must satisfy these before its phase gate or feature can be marked Done:
- [ ] Feature spec and plan read; scope and acceptance criteria stated in task notes.
- [ ] Contracts defined before adapters; request/result DTOs, errors, versioning,
      capability metadata, permissions, risk, timeout and cancellation documented.
- [ ] Component boundaries respected; architecture tests updated when a boundary is added.
- [ ] Unit, contract, integration, failure, permission/security, and accessibility-impact
      tests appropriate to the feature added and passing.
- [ ] PowerShell modules (when present) pass Pester and PSScriptAnalyzer and follow the
      approved host protocol; no embedded large scripts in C# strings.
- [ ] C# builds with nullable enabled, no new unexplained warnings, XML docs on public
      interfaces.
- [ ] Logs/telemetry correlated, useful, retention-bounded, privacy-safe (no secrets or
      excessive user content).
- [ ] Cancellation, timeout, recovery/rollback and data-migration behaviour documented and
      tested.
- [ ] User help, architecture references, feature spec/plan status and ADRs updated.
- [ ] Security/threat review, accessibility impact, migration review and performance
      measurement recorded for the phase.
- [ ] Exact commands, outputs, environment, limitations and remaining work reported.

---

## Phase 0 - Repository and technical validation

**Status:** Complete (2026-12-20) - exit gate met with recorded limitations
**Roadmap gate:** Clean build, reproducible environment, hybrid boundary proven, no
unresolved critical security design.

### Milestones

| ID | Milestone | Status | Evidence / notes |
|---|---|---|---|
| 0.1 | Initialize repository baseline and inventory supplied source | Done | Commit `9648b2d`; `.gitignore`, `.gitattributes`, `_LEGACY/` and CIE vendored in-tree |
| 0.2 | Audit CIE source, tests, targets, API surface and doc drift | Done | Commit `6816f46`; `plans/F03_cie_baseline_audit.md`; CIE baseline builds (`net8.0`) and 191 tests pass; drift register D1-D6 |
| 0.3 | Validate .NET / Windows SDK / WinUI 3 / PowerShell versions and target framework | Done | ADR-0001 (`net10.0` NOVA, CIE `net8.0`) and ADR-0003 (WinUI 3 `Microsoft.WindowsAppSDK 2.7.2` on `net10.0-windows10.0.19041.0`; validated Windows x64 build `10.0.26300` only; Windows 10 not promised). Spike B Release build, local launch and MSIX proof; `winapp` CLI unavailable locally |
| 0.4 | Line-by-line legacy audit of `_LEGACY/Bot.bat` and `_LEGACY/Bot2.bat` | Done | Commit `b434017`; `docs/LEGACY_BEHAVIOR_MAP.md`: static audit (scripts not executed); 45 label occurrences / 43 keys in `Bot.bat` and 107 / 103 in `Bot2.bat`; all literal targets, duplicates, side effects, resources, dispositions and required feature tests recorded |
| 0.5 | Spike A - PowerShell runtime strategy | Done | ADR-0002; `spikes/NOVA.Spike.PowerShell/` built and passed on target `pwsh 7.6.11`: in-process cold median 27.643 ms / warm 0.432 ms / p95 0.550 ms / WS 95.79 MB; worker cold 1,264.69 ms / warm 1.796 ms / p95 2.591 ms / WS 98.8 MB / private 39.81 MB; typed/structured validation, allow-list, raw command/malformed/hash rejections, error isolation, cancel/timeout 264.80-295.06 ms; worker is production default, target PS 7.6.11; Pester 11/0, PSSA 0 findings |
| 0.6 | Spike B - WinUI 3 build workflow | Done | ADR-0003; `spikes/NOVA.Spike.WinUI/` Release build 0 warnings/0 errors; local launch wrote `window-loaded` marker and exited 0; `dotnet publish` with `WindowsPackageType=MSIX` + `WindowsAppSDKSelfContained=true` produced unsigned 60,152,432-byte MSIX. Dotnet CLI workflow proven; Visual Studio/Windows SDK components not required by the tested commands; `winapp` CLI unavailable locally |
| 0.7 | Spike C - CIE adapter console harness | Done | `spikes/NOVA.Spike.CieHarness/` references actual CIE assemblies via `NOVA.Language` on `net10.0`; `spike-c-report.json`: 2 isolated sessions; `open notepad` -> `ReadyForPlanning` declarative proposal; clarification -> `AskForSlot` + in-session follow-up; cross-session follow-up rejected; no new OS processes or execution members. F03 remains In progress |
| 0.8 | Spike D - Capability boundary proof | Done | `spikes/NOVA.Spike.CapabilityBoundary/` + `tests/NOVA.Spike.CapabilityBoundary.Tests/` 17 passed; read-only + mocked write capabilities; plan validation, deny-by-default authorization, exact-plan-hash single-use confirmation, cancellation, 36 audit events without parameter content; `spike-d-report.json` PASS |
| 0.9 | Spike E - SQLite persistence prototype | Done | ADR-0004; `spikes/NOVA.Spike.Persistence/` + `tests/NOVA.Spike.Persistence.Tests/` 18 passed; SQLite 3.54.0 schema v2 WAL migrations, rollback/commit, future/negative/corrupt rejection, parameterized repos with escaped wildcards, online backup/restore (13.709 ms / 11.815 ms), 32 concurrent inserts; `spike-e-report.json` PASS |
| 0.10 | Solution, dependency boundaries, CI and baseline test report | Done | `NOVA.sln` builds Debug/Release; **92 NOVA tests** (57 language, 17 boundary, 18 persistence) and **191 CIE tests** pass; `.github/workflows/ci.yml` + `eng/verify-phase0.ps1` run builds/tests/Spikes/Pester/PSScriptAnalyzer; `eng/check-powershell.ps1` 0 findings on 7 files; Pester 11/0; pack 96/96; `docs/PHASE_0_BASELINE_REPORT.md`. Limitation: hosted CI not run (no remote) |
| 0.11 | Record spike evidence, decisions/ADRs and Phase 0 review | Done | `docs/adr/ADR-0001`-`ADR-0004`; `docs/DECISION_REGISTER.md` decisions 1-5 resolved, 6-8 open; `docs/PHASE_0_BASELINE_REPORT.md`; `docs/PHASE_0_REVIEW.md` (security, privacy, migration, accessibility, performance, remaining work) |

### Phase 0 exit gate (all required)

- [x] Repository baseline imported and CIE baseline audited with tests passing (0.1, 0.2)
- [x] Legacy batch behaviour mapped and dispositioned (0.4)
- [x] PowerShell hosting strategy and version/module target selected with measurements (0.5, ADR-0002)
- [x] WinUI 3 build workflow proven and support matrix documented (0.6, ADR-0003)
- [x] CIE adapter harness proves known intent + clarification + no OS action (0.7)
- [x] Capability boundary proof covers validation, authorization, confirmation, cancellation, audit (0.8)
- [x] SQLite migrations/transactions/backup/schema rejection proven (0.9)
- [x] CI workflow runs build, .NET tests, Pester and PSScriptAnalyzer; baseline report attached (0.10) - verified locally through `eng/verify-phase0.ps1`; hosted Actions run not performed (no remote)
- [x] Clean build and reproducible environment recorded for supported Windows matrix (Windows x64 build `10.0.26300` only; see ADR-0003)
- [x] No unresolved critical security design issue (see `docs/PHASE_0_REVIEW.md`)

**Gate status:** **MET** (2026-12-20) with limitations carried forward:
- Hosted GitHub Actions has not run because the repository has no remote; the workflow
  mirrors the locally passing `eng/verify-phase0.ps1` pipeline.
- `winapp` CLI could not be installed locally; WinUI proof used the .NET CLI and the
  optional VS Code launch configuration is unverified.
- Validated matrix is Windows x64 build `10.0.26300` only; Windows 10, other Windows 11
  builds, x86/ARM64 and clean-VM install/update/rollback were not tested.
- Packaged PowerShell worker launch from MSIX, MSIX signing, symbol packaging
  prerequisite (`mspdbcmf.exe`) and clean-VM lifecycle remain F29 validation.
- Phase 0 spikes are evidence, not production features: F08 must add production host
  policy/pool/queue/output validation; F27 must add lifecycle locking, restore conflict
  preview/consent and encryption-at-rest; F03 remains In progress for its remaining work.

---

## Phase 1 - Application foundation (F01, F26, F28)

**Status:** Complete (2026-12-21) - gate MET with recorded limitations.
**Roadmap gate:** Desktop shell starts, routes work, logs are privacy-safe, settings
migrate safely.

### F01 - Desktop shell and navigation (P0) - Done (2026-12-21)
Build: WinUI 3 desktop control center and app lifecycle; main window; navigation
service; route registry; view-model base; responsive sidebar; empty-state pages; health/
status indicators wired after services exist. Routes: Dashboard, Assistant, Console,
Automation, System, Files, Applications, Capabilities, Plugins, Activity, Settings, Help.
Prove: navigation tests, launch/close tests, keyboard traversal, resize/layout checks,
reduced-motion and screen-reader checks; no view directly invokes OS or PowerShell
operations.
Acceptance: app starts reliably; every route opens; no view bypasses application services.

Delivered (2026-12-21):
- `NOVA.Contracts.Navigation`: `RouteIds` (12 stable IDs), `RouteDefinition`,
  `NavigationResult`, `NavigationChangedEventArgs`.
- `NOVA.Core.Navigation`: `RouteRegistry` (grouped routes, titles, descriptions,
  glyphs), `INavigationService`, `NavigationService` (route validation, duplicate
  suppression, bounded 50-entry history/back, change event).
- `NOVA.App`: `Pages/ShellPage` (NavigationView built from the registry, back button,
  content frame, route title, InfoBar feedback, theme application),
  `Pages/DashboardPage`, `Pages/ActivityPage`, `Pages/SettingsPage`,
  `Pages/PlaceholderPage`, `Services/RoutePageMap`, `Services/AppServices` composition
  root. Removed the preflight `MainPage` scaffold.
- Local launch smoke hook `NOVA_DATA_DIR` for isolated data directories (in addition to
  `NOVA_APP_MARKER`/`NOVA_APP_AUTOCLOSE_MS`) and `eng/smoke-phase1.ps1`.
- `tests/NOVA.Core.Tests.NavigationServiceTests` (6 tests) and
  `ArchitectureBoundaryTests` (Core/Contracts/App pages contain no process or PowerShell
  invocation tokens).
- Verified: `eng/smoke-phase1.ps1` opened all 12 routes (exit 0, `window-loaded`, 12
  `shell.start` records); Debug and Release local launch wrote `window-loaded` and exited
  0; Debug and Release builds 0 errors/0 NOVA warnings; Release MSIX publish produced
  `NOVA.App_1.0.0.0_x64.msix` (60,308,907 bytes, non-fatal `mspdbcmf.exe` warning).
- Accessibility walkthrough (2026-12-21, validated Windows x64 host, `winapp ui` 0.8.0
  UI Automation): keyboard Tab order reached pane toggle, navigation items and page
  actions; Down/Enter keyboard activation opened every one of the 12 routes; Back
  returned to the previous route; Settings controls, Activity cards and export-preview
  dialog exposed accessible names; resizing to 900x600 and 520x500 collapsed the pane to
  compact mode with a keyboard-operable "Open/Close Navigation" toggle and scrollable
  content; reduced-motion checkbox toggled by keyboard and persisted to settings JSON;
  no custom decorative animation exists in the app.
- [x] Manual keyboard-only traversal, screen-reader (Narrator) label/focus review,
      resize/layout check and reduced-motion visual check on the validated host
      (performed as a UI Automation-driven walkthrough; a human Narrator session remains
      recommended for future visual changes).

### F26 - Activity, diagnostics and audit (P0) - Done (2026-12-21)
Build: event schema with correlation IDs; log sinks; redaction; retention; activity UI;
diagnostic export preview; corrupt-log recovery.
Prove: secret redaction, retention, concurrent writes, corrupt-log recovery and export
tests; logs are useful and privacy-safe.
Acceptance: every action has an auditable status without logging secrets or excessive
content.

Delivered:
- `NOVA.Contracts.Activity`: status/severity enums, `ActivityEvent`,
  `ActivityEventDraft`, `ActivityQuery`, `ActivityPage`, `DiagnosticExportPreview`,
  `DiagnosticExportResult`, `ActivityRecordResult`.
- `NOVA.Core.Activity`: `ActivityRedactor` (sensitive key names, bearer/JWT/provider
  tokens, key=value credentials, URI credentials, user-profile path replacement, text
  and metadata length caps), `JsonlActivityStore` (append, day/max-entry retention,
  corrupt-line skip and repair on next write, atomic rewrite, serialized concurrent
  writes, redacted export), `IActivityService`, `ActivityService`.
- `NOVA.App`: `ActivityPage` (status filter, refresh, export preview dialog, redacted
  diagnostic export) and `AppServices` auditing of shell start, navigation, settings
  save/reset and export.
- Privacy settings integration: retention days, max entries and target-summary toggle
  from F28 settings.
- Verified: `NOVA.Core.Tests.ActivityServiceTests` (10 tests) cover secret/metadata
  redaction, target-summary privacy toggle, invalid drafts, day/max-entry retention,
  corrupt-line skip and repair, 40 concurrent writes, query filters/truncation, export
  preview/export content and redaction limits; route smoke verified 12 `shell.start`
  records.
Limitations: local JSON Lines storage only; encrypted-at-rest storage, archive
import/export and a dedicated retention UI beyond settings are deferred to F27/F29. No
remote telemetry is implemented.

### F28 - Settings and configuration (P0) - Done (2026-12-21)
Build: typed options; layered configuration; migrations; validation feedback; settings UI;
last-known-good recovery; mandatory security controls cannot be disabled by settings.
Prove: invalid config, future schema, concurrent update, permission settings and rollback
tests.
Acceptance: invalid configuration fails safely and never disables mandatory security
controls.

Delivered:
- `NOVA.Contracts.Settings`: schema v1 settings records (application/start route,
  appearance/theme/reduced motion, language/verbosity, privacy/retention, diagnostics,
  disabled modules), validation/load/save results, `MandatorySecurityPolicy` constants
  (confirmation required, no elevation, no raw shell execution).
- `NOVA.Core.Settings`: `SettingsValidator` and `SettingsService` (built-in defaults,
  validated JSON user layer, schema/future rejection, corrupt/future primary fallback to
  last-known-good, atomic save with valid-backup promotion, validation failures preserve
  active settings, serialized `UpdateAsync`, reset).
- `NOVA.App`: `SettingsPage` with typed controls, validation error feedback, save/reset
  confirmation, mandatory security-control note and theme application through the shell.
- Verified: `NOVA.Core.Tests.SettingsServiceTests` (16 tests) cover defaults, round-trip,
  privacy ranges, invalid start route/theme/language/modules, future schema fallback,
  corrupt primary fallback, rollback preservation, 20 concurrent updates with no lost
  changes, reset, mandatory security constants not persisted, unknown JSON properties
  ignored and camelCase versioned output; `ArchitectureBoundaryTests` verify Core
  references no PowerShell/Windows App SDK packages.
Limitations: schema v1 is the baseline (no older migration exists yet); machine/feature/
session override layers and settings import/export remain for future features and F27.
Settings for not-yet-implemented features (voice, memory, notifications, PowerShell
policy) will be added with those features.

### Phase 1 exit gate
- [x] F01, F26, F28 complete by Definition of Done with acceptance evidence
- [x] Shell starts and every route opens; no view touches OS/PowerShell directly
- [x] Activity/audit records cover actions and redact secrets
- [x] Settings validate, migrate, recover last-known-good and preserve security controls
      (schema v1 baseline; future schema rejected and last-known-good restored)
- [x] UI accessibility, keyboard, screen-reader and reduced-motion checks pass (UI
      Automation walkthrough on validated host; human Narrator pass recommended for
      future visual changes)
- [x] Cross-cutting expectations recorded

**Gate status:** MET (2026-12-21) with recorded limitations: hosted GitHub Actions run
`50841600361` for `8c1c28a` succeeded (later commits need their own hosted run);
no clean-VM/Windows 10/x86/ARM64 validation; settings schema v1 baseline; local JSONL
activity only (no encryption at rest or remote telemetry).

---

## Phase 2 - Language and conversation (F02, F03, F04, F17)

**Status:** Complete (F02, F03, F04 and F17 Done; gate MET 2026-12-22 with recorded limitations)
**Roadmap gate:** Deterministic interpretation and isolated sessions; no execution path
from NLP alone.

### F03 - CIE language engine integration (P0) - Done (2026-12-21)
Delivered (`4583f03`):
- `NOVA.Contracts.Language`: `ILanguageService`, `ILanguageSession`,
  `InterpretationEnvelope` schema v1, typed outcomes/confidence/moves/slots/candidates,
  `PlanProposal` explicitly unverified, configuration result types,
  `ForeignLanguageSessionException`; contracts reference no engine assembly.
- `NOVA.Language`: `CieLanguageService` (owned session registry, foreign/closed session
  rejection, cancellation pass-through, all-or-nothing intent configuration loading) and
  `InterpretationMapper` (explicit enum mapping, plan only for `ReadyForPlanning`, slot
  type enriched from resolved intent definition).
- 57 tests covering flows, failure paths, configuration, concurrency, mapper safety and
  architecture boundaries; `InterpretationFlowTests`, `SessionContractTests`,
  `ConfigurationLoadingTests`, `MapperTests`, `ArchitectureTests`.
- Phase 0 Spike C (`spikes/NOVA.Spike.CieHarness/`, `artifacts/phase0/spike-c-report.json`):
  2 isolated sessions; `open notepad` produced a declarative `application.launch` proposal;
  `open an application` produced `NeedsClarification` / `AskForSlot` and follow-up
  `notepad` resolved in the same session only; cross-session follow-up rejected; no new
  OS processes and no execution-named member/reference in the language layer.

Completion slice (2026-12-21):
- [x] Expose the language service through the relevant application service / conversation
      surface (and CLI where applicable) without granting execution authority:
      `LanguageInterpretationService` in `NOVA.Core`, composed by `AppServices`, exposed
      through the Assistant route `AssistantPage` (outcome, prompt/options, slots,
      declarative proposal labeled NOT executed, Reset session). No CLI project exists
      yet, so CLI exposure is deferred to F22 (decision 8 open).
- [x] Exercise a deterministic disambiguation utterance end-to-end: configured
      `demo.first`/`demo.second` tie on `tune radio` -> `NeedsDisambiguation` with two
      options and no plan; in-session follow-up resolves; other sessions stay isolated;
      negated reply rejects and clears the pending choice. Covered in
      `DisambiguationFlowTests` (4 tests) and `LanguageInterpretationServiceTests` through
      the real adapter (end-to-end with activity audit).
- [x] Timeout, cancellation, telemetry, recovery and privacy hardening review: 5 s
      bounded timeout plus cancellation token, session recycle on timeout/cancellation/
      failure, safe user messages, over-length input rejection (8,000 chars), serialized
      concurrent requests, privacy-minimized activity metadata with tests asserting raw
      input/secrets never reach the JSONL log, activity failure isolation.
- [x] Re-run regression corpus, multi-session concurrency, malformed config and
      no-side-effect tests after integration; CIE unmodified (191 tests pass).
- [x] Final F03 exit evidence and feature plan status update: full local verification
      PASS; Debug/Release 0 errors/0 NOVA warnings; NOVA tests **141 passed**
      (language 61, core 45, boundary 17, persistence 18); CIE 191 passed; smoke 12/12;
      UI Automation verified ready/clarification/follow-up/reset; Pester 11/0;
      PSScriptAnalyzer 0 findings on 8 files; pack 96/96; see evidence log.
Acceptance: **MET** - NOVA receives structured interpretations for all six outcomes while
CIE remains unable to execute OS actions. Limitations: live ambiguity needs configured
intents (demo domain has no overlap); Assistant page is an F03 preview, not the full F02
conversation surface; no CLI yet; local JSONL activity only.

### F04 - Dialogue, clarification and context (P0) - Done (2026-12-22)
Delivered:
- `NOVA.Contracts.Language`: `LanguageSessionActionStatus`,
  `LanguageSessionActionResult`, and `SessionExpired`/`IsCorrection` result metadata.
- `LanguageInterpretationService`: idle context expiry default 5 minutes using
  `TimeProvider`, `SessionIdleTimeout`, `AbandonPendingAsync` (cancels a pending
  question while keeping the session usable), `InterpretCorrectionAsync` (clears pending
  context and starts fresh in the same session, or replaces expired context), and
  privacy-safe `language.session.expired`/`language.session.abandon`/`language.correct`
  audits. Timeout/cancellation/failure recovery remains intact.
- `AssistantPage`: validation feedback for re-asked slots, expiry/reset/abandon states,
  live-region prompt/status updates, accessible `Correct request` and
  `Abandon clarification` controls; proposals remain labeled NOT executed.
- Tests: missing/invalid slots, ambiguity, negation, question-vs-command, session
  isolation, cancel/topic-change abandon, idle expiry/resumption, explicit abandon,
  explicit correction, expiry before correction, pre-cancel, adapter-failure recovery
  and privacy-safe logs (64 language tests, 16 language coordinator tests).

Completion evidence:
- [x] Map dialogue outcomes/prompts/validation to UI without execution authority.
- [x] Keep session state isolated and prove clarification resumes the correct session.
- [x] Add timeout/abandon behaviour, idle context expiry and explicit user corrections.
- [x] Run full local verification: `eng/verify-phase0.ps1` PASS, Debug/Release 0
      errors/0 NOVA warnings, NOVA tests **151 passed** (language 64, core 52, boundary
      17, persistence 18), CIE 191 passed unmodified, smoke 12/12, UI Automation
      walkthrough, Pester 11/0, PSScriptAnalyzer 0 findings, pack 96/96.
- [x] Update feature plan/spec, boundaries, observability, UX, test strategy, hybrid
      architecture and README; see evidence log.
Acceptance: **MET** - ambiguous or incomplete requests never execute; clarification,
abandon, expiry and correction remain session-scoped. Limitations: explicit correction
does not persist vocabulary learning (F17); at F04 completion the Assistant page was not
yet the full F02 history/composer (F02 later delivered it); no CLI yet; local JSONL
activity only.

### F02 - Assistant conversation (P0) - Done (2026-12-22)
Delivered:
- `NOVA.Contracts.Conversation.ConversationContracts`: entry kinds (`UserMessage`,
  `AssistantReply`, `ProposedOperation`, `Notice`), display-only structured
  `ConversationActionCard`/`ConversationActionStep` records with untrusted claims named
  as claimed, immutable `ConversationSnapshot`, staged `ConversationProgress`, and
  turn/control result wrappers. No execution-named members, OS APIs or engine references.
- `NOVA.Core.Conversation.ConversationResponseBuilder`: maps language envelopes to plain
  assistant text replies and structured declarative action cards only for
  `ReadyForPlanning` with a proposal; all other outcomes stay text-only and state that no
  operation was proposed.
- `NOVA.Core.Conversation.ConversationService`: serialized turns through F03/F04
  `LanguageInterpretationService`, preparing/interpreting/completed progress,
  cancellation/timeout/failure/reset/expiry integration, abandon notice preserving the
  session, explicit correction marker, and bounded (default 200), monotonic,
  session-scoped in-memory history with no durable transcript files or new activity
  categories.
- `AppServices` composition and rebuilt `AssistantPage`: scrollable text-first history,
  multiline composer, Send/Cancel/Correct request/Abandon clarification/Reset session,
  indeterminate progress status, InfoBar feedback, role-labeled distinct text replies and
  NOT-executed action cards with step/parameter/claim details and accessible names/live
  regions.
- Tests: 15 `ConversationServiceTests` plus 1 conversation-contract boundary test cover
  offline ready reply/action card/progress, clarification/follow-up, empty/whitespace/
  multiline/injection-like text, long-input rejection, mid-flight and pre-cancelled turns,
  adapter failure/timeout recovery, bounded history/no durable files, idle expiry,
  abandon/reset, explicit correction, non-ready text-only outcomes, concurrent
  serialization, privacy-safe activity and disposal lifecycle.

Completion evidence:
- [x] Text-first conversation surface with session history, composer, progress status,
      cancellation and structured action cards; connected to CIE only via F03/F04.
- [x] Offline conversation clearly distinguishes assistant text replies from proposed
      operations (structurally distinct entries/cards labeled NOT executed).
- [x] Message/history persistence-in-session, long-input, cancellation, empty input,
      multiline, UI accessibility and privacy tests/checks passed.
- [x] Full local verification: `eng/verify-phase0.ps1` PASS, Debug/Release 0 errors/0 NOVA
      warnings, NOVA tests **167 passed** (language 64, core 68, boundary 17, persistence
      18), CIE 191 passed unmodified, smoke 12/12, UI Automation walkthrough, Pester 11/0,
      PSScriptAnalyzer 0 findings, pack 96/96.
- [x] Updated F02 plan/spec, boundaries, hybrid architecture, observability, UX, test
      strategy, CIE integration, README and pack hashes; see evidence log.
Acceptance: **MET** - conversation works offline through the deterministic CIE adapter and
clearly distinguishes text replies from declarative proposed operations, which are never
executed from the conversation layer. Limitations: staged progress with indeterminate bar
(no token streaming); history is in-memory and session-scoped only (F16 owns durable
memory); no CLI yet (F22, decision 8 open); local JSONL activity only.

### F17 - Vocabulary, synonyms and learning (P1) - Done (2026-12-22)
Delivered:
- `NOVA.Contracts.Learning`: `VocabularyLearningState` (`Suggested`, `Observed`,
  `Approved`, `Rejected`), `VocabularyEntry`, `VocabularyCorrection`,
  `VocabularySnapshot` with `CurrentSchemaVersion = 1` and `Empty`, `VocabularyIntent`,
  `VocabularyLearningStatus`/`Result`, `VocabularyPersistenceStatus`/`Result`,
  `IVocabularyLearningService` and `IVocabularyLearningStore`; no execution-named
  members or OS/process references.
- `NOVA.Core.Learning.VocabularyDatabase`: `Microsoft.Data.Sqlite 10.0.16` database at
  `DataDirectory/learning/vocabulary.db` with WAL journal mode, parameterized SQL,
  CHECK constraints, `PRAGMA user_version = 1`, transactional migration and atomic
  phrase + correction save; corrupt files and negative/newer schema versions are
  rejected fail-closed.
- `NOVA.Core.Learning.VocabularyLearningService`: validates/normalizes phrases (trim,
  collapse whitespace, lowercase, max 200 chars) and declared intent ids, deduplicates
  phrase variants, records explicit corrections as suggestions, promotes repeated
  observations to `Observed` without auto-approval, requires explicit approve before
  recognition may use a phrase, keeps rejected phrases inert until explicitly
  re-approved, demotes a changed approved mapping to `Suggested` (or removes it via
  forget), serializes mutations, persists across restart, records privacy-minimized
  `learning` activity (no raw phrase text) with activity failures swallowed, clears
  active learning on failed load, falls back to in-memory changes with warning on save
  failure, and writes no executable files.
- `NOVA.Language`: `CieLanguageService` maps CIE learning states/corrections/snapshot
  through the adapter port and adds a narrow approved-phrase bridge only when the engine
  returns `Unknown` for a non-question, non-negated, non-past, non-conditional utterance
  with `UseApprovedLearning` enabled; slot-free intents build a declarative plan through
  the normal planner, required-slot intents return text-only `Recognized` with a
  clarification prompt, existing interpretations are never overridden and raw phrase
  text is never embedded in plans. `InterpretationMapper` contains the learned envelope
  builders; CIE remains unmodified.
- `NOVA.App`: `AppServices` shares one `CieLanguageService`, exposes `Vocabulary` and
  startup `VocabularyLoadResult`; `AssistantPage` adds the "Vocabulary learning" card
  with live status, target-intent selector, phrase box, `Record suggestion` and
  `Learn last correction` buttons, accessible Approve/Reject/Forget review rows,
  explicit state/effect copy and safe invalid/persistence/load failure messaging.
- Tests: `NOVA.Language.Tests.LearningVocabularyTests` (13 cases) covers unapproved
  isolation, approval recognition, required-slot text-only behavior, non-override of
  existing interpretations, question/negation/past/conditional guards, reject/forget,
  repeated observations, mapping replacement, injection-like phrase content and
  snapshot import; `NOVA.Core.Tests.VocabularyLearningServiceTests` (15 tests) covers
  transitions, duplicates, poisoning/regression behavior, SQLite persistence across
  restart, corrupt/unsupported-schema fail-closed recovery, save-failure fallback,
  invalid inputs, cancellation, concurrency, activity privacy/failure isolation, no
  executable files and disposal; architecture tests guard contracts/layers. Total NOVA
  tests **195 passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 83).
- Completion evidence:
  - [x] Review-gated vocabulary workflow with `Suggested`/`Observed`/`Approved`/
        `Rejected` transitions, duplicate/variant handling and changed-mapping review.
  - [x] Explicit approval required before recognition; rejected/forgotten/unapproved
        phrases cannot affect recognition; poisoning attempts and regression corpus
        covered by tests.
  - [x] Versioned SQLite persistence (`vocabulary.db`, schema v1) surviving restart
        with fail-closed corrupt/newer-schema handling and in-memory warning fallback
        on save failure.
  - [x] Learning never writes executable code; only `vocabulary.db` and SQLite WAL/SHM
        sidecars are written; no execution path from learning/NLP layers; CIE
        unmodified.
  - [x] Privacy-minimized `learning` activity with no raw phrase text and
        activity-failure isolation.
  - [x] Accessible Assistant review queue UI and safe failure feedback verified by
        `winapp ui` UI Automation on isolated data.
  - [x] Full local pipeline **PASS** (`C:\Temp\opencode\f17-verify.log`): pack 96/96;
        Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings);
        NOVA tests **195 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E
        PASS; unsigned development MSIX publish; smoke 12/12 routes exit 0 with markers
        and 12 `shell.start` records (`C:\Temp\opencode\f17-smoke.log`); Pester 11/0;
        PSScriptAnalyzer 0 findings across 8 files.
  - [x] Updated F17 plan/spec, component boundaries, hybrid architecture,
        observability, UX, test strategy, CIE integration, data/memory, security,
        README and pack hashes; see evidence log.

Acceptance: **MET** - unapproved (suggested/observed/rejected/forgotten) phrases cannot
affect recognition; only explicitly approved phrases may act as declarative intent hints
when the engine cannot otherwise recognize an utterance, and learning never writes
executable code. Limitations: learned vocabulary is exact-phrase only (no fuzzy or
stemmed synonym expansion); the local SQLite database is plaintext without encryption at
rest; no CLI vocabulary surface yet (F22, decision 8 open); local JSONL activity only;
UI walkthrough is automated UI Automation rather than a human Narrator/visual pass.

### Phase 2 exit gate
- [x] F02, F03, F04, F17 complete by Definition of Done with acceptance evidence
- [x] All six interpretation outcomes handled deterministically; isolated sessions proven
- [x] Ambiguous/incomplete requests never execute; clarification resumes correct session
- [x] Conversation surface distinguishes replies from proposed operations
- [x] Unapproved vocabulary cannot affect recognition; learning writes no code
- [x] Architecture tests prove no execution path from NLP/language layer
- [x] Cross-cutting expectations recorded

**Gate status:** MET (2026-12-22) with recorded limitations (validated Windows x64 build
`10.0.26300` only; local JSONL activity without encryption; unencrypted local SQLite
vocabulary store; no CLI yet; clean-VM/signing/packaged worker validation remains F29).
No later phase is claimed yet.

---

## Phase 3 - Capability and security core (F05, F06, F07)

**Status:** Complete (F05 Done 2026-12-22; F06 Done 2026-12-23; F07 Done 2026-12-23; gate MET with recorded limitations)
**Roadmap gate:** End-to-end test proves deny-by-default and exact-plan confirmation.

### F05 - Capability registry (P0) - Done (2026-12-22)
Build: typed capability contracts and metadata (stable ID, version, display name,
description, category, input/output schema, permissions, risk tier, enabled state,
implementation kind, timeout, cancellation, idempotency, OS requirements, verification
strategy); built-in registry; declarative manifest loading; duplicate/dependency
validation; capability browser and diagnostics.
Prove: schema validation, duplicate IDs, unknown version, disabled capability and
malicious manifest tests.
Acceptance: only registered, enabled, compatible capabilities can be resolved.

Delivered:
- `NOVA.Contracts.Capabilities.CapabilityContracts`: `CapabilityContract` limits and
  schema/registry versions, risk (`ReadOnly`, `LowImpactWrite`, `Moderate`, `HighImpact`,
  `Restricted`), implementation kind (`CSharp`, `PowerShell`, `Plugin`), parameter types
  (`String`, `Boolean`, `Integer`), platform/architecture enums,
  `CapabilityRuntimeEnvironment` (current process detection), compatibility requirement,
  typed input/output descriptors, `CapabilityDescriptor`, `CapabilityRegistration`,
  resolution status/result (`Resolved`, `NotFound`, `Disabled`, `VersionMismatch`,
  `Incompatible`), manifest issue/load/snapshot models and `ICapabilityRegistry`
  (`ManifestDirectory`, `Environment`, `Resolve`, `GetSnapshot`, `LoadManifestsAsync`).
  No execution-named members or OS/process references.
- `NOVA.Core.Capabilities.BuiltInCapabilityCatalog`: 7 enabled metadata entries aligned to
  CIE's demo domain (`system.info.read`, `application.launch`, `system.shutdown`,
  `file.search`, `file.delete`, `system.volume`, `communication.email.send`) with
  category, typed bounded inputs/outputs, permissions, risk/confirmation, idempotency,
  cancellation, timeout, logical implementation reference, Windows/`10.0.17763`/x64
  compatibility and verification strategy. Metadata only; no adapter is bound.
- `NOVA.Core.Capabilities.CapabilityValidator` + `CapabilityManifestLoader`: strict
  manifest schema `"1"` loading from top-level `*.json` in `DataDirectory/capabilities`;
  bounded files/capabilities/fields/inputs/outputs/permissions/dependencies; strict
  UTF-8; unknown fields, comments, trailing commas and numeric enums rejected; reparse
  points and >256 KiB files rejected; safe lowercase dot-separated IDs/permissions and
  safe logical implementation references (no paths, commands or `..`); unique IDs within/
  across manifests and against built-ins (built-ins never overridden); dependencies must
  exist and be acyclic; non-read-only risk requires confirmation; `Restricted` must be
  disabled; per-manifest atomic acceptance; diagnostics use bounded safe codes/messages/
  source names and never echo raw manifest content.
- `NOVA.Core.Capabilities.CapabilityRegistry`: validates built-ins at construction,
  serializes reloads with a semaphore, swaps immutable snapshots atomically, preserves
  the previous snapshot on cancellation, resolves only registered + enabled + runtime-
  compatible capabilities whose dependencies recursively resolve, and records
  privacy-minimized `capabilities` activity (`capabilities.registry.loaded`,
  `capabilities.manifest.rejected`) with failures swallowed. No files are written and
  nothing is executed.
- `NOVA.App`: `AppServices` composes `Capabilities`, `CapabilitiesLoadResult` and
  `ReloadCapabilitiesAsync()`, loading manifests at startup with safe fallback; new
  `CapabilitiesPage` replaces the placeholder on the `capabilities` route with a
  read-only summary, filter, reload action, InfoBar, issue card and per-capability cards
  with accessible names and explicit metadata-only implementation wording.
- Tests: `NOVA.Core.Tests.CapabilityRegistryTests` (20 tests) covers special cases below;
  `ArchitectureBoundaryTests` adds a capability-contract no-execution-member guard.
  Total NOVA tests **216 passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests`
  104, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18).

Completion evidence:
- [x] Typed metadata contract, built-in registry, declarative manifest loading,
      duplicate/dependency validation, capability browser and diagnostics implemented.
- [x] Resolution tests prove only registered, enabled, compatible capabilities with
      available dependencies resolve; unknown ID, version mismatch, disabled,
      platform/min-version/architecture incompatible and dependency-unavailable cases
      return typed failures with no descriptor.
- [x] Schema validation, duplicate IDs, unknown version, disabled capability and
      malicious manifest tests cover malformed/unknown-field/numeric-enum JSON,
      unsupported schema, oversize/invalid-UTF-8 files, traversal IDs/references,
      unconfirmed side-effect risk, enabled `Restricted`, invalid fields, unknown
      dependencies and cycles; diagnostics never echo raw content.
- [x] Read-only, accessible Capabilities browser verified by `winapp ui` UI Automation
      on isolated data: valid manifest accepted, malicious manifest safely rejected with
      diagnostics, filter narrowed to `demo.notes.list`, reload surfaced warning.
- [x] Full local pipeline **PASS** (`C:\Temp\opencode\f05-verify.log`): pack 96/96;
      Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings);
      NOVA tests **216 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E
      PASS; unsigned development MSIX publish; smoke 12/12; Pester 11/0;
      PSScriptAnalyzer 0 findings across 8 files.
- [x] Updated F05 plan/spec, `CAPABILITY_CONTRACT.md`, component boundaries, hybrid
      architecture, observability, UX, test strategy, data/memory, security, README and
      pack hashes; see evidence log.

Acceptance: **MET** - only registered, enabled and runtime-compatible capabilities whose
dependencies also resolve return metadata; no execution path exists. Limitations:
metadata/registry only (F06 planning/execution and F07 authorization/confirmation tokens
are next); built-in implementation references are logical identifiers with no bound
adapter; one declared version per capability with no ranges/multi-version catalog;
manifests are unsigned (F23 trust model open); no CLI capability surface yet (F22,
decision 8 open); UI verification is automated UI Automation rather than a human
Narrator/visual pass; local JSONL activity only.

### F06 - Planning and execution pipeline (P0) - Done (2026-12-23)
Build: plan DTOs; dependency resolver; preflight validator against the registry;
executor; progress events; cancellation and typed outcomes (Success, Partial, Failed,
Cancelled, TimedOut, OutcomeUnknown); verification and reporting; keep planning separate
from NLP and adapters.
Prove: plan ordering, invalid parameters, timeout, cancellation, partial failure, unknown
outcome and idempotency tests.
Acceptance: no plan executes until preflight and authorization complete; results are
verified and reported.

Delivered:
- `NOVA.Contracts.Execution`: `PlanContract` schema `"1"`/limits (16 steps, 10,000-char
  strings, 30 s default/300 s max timeout), typed `PlanParameterValue`, `PlanStepDraft`,
  `PlanDraft` (including `FromLanguageProposal` and `FromConversationActionCard` untrusted
  mappings), `PlanValidationIssue`/`PlanValidationResult`, `ValidatedPlanStep`/`ValidatedPlan`
  (hash, descriptor snapshots, definition hashes, resolved order, required permissions,
  confirmation flag, highest risk), `PlanAuthorizationRequest`/`Decision`/`IPlanAuthorizer`,
  `PlanExecutionRequest`/`Result`, statuses/enums, verification, progress,
  `IPlanStepVerifier`, `ICapabilityImplementation`/`ICapabilityImplementationLookup`.
- `NOVA.Core.Execution`: `PlanPreflightValidator` (registry resolution, typed/range/
  required/unknown parameter checks, step ID/dependencies/cycles, restricted capability
  rejection, existing-plan revalidation, privacy-safe diagnostics), `PlanDependencyResolver`,
  `PlanCanonicalizer`, `PlanExecutor` (preflight/hash/descriptor revalidation before and
  after authorization, fail-closed authorizer, all-implementations precondition, ordered
  fail-fast steps with no automatic retries, descriptor timeout, cooperative cancellation,
  isolated progress/activity, typed outcomes and retry safety, verification before
  reporting outputs), `DenyAllPlanAuthorizer`, `DeclaredOutputStepVerifier`,
  `CapabilityImplementationRegistry` and `PlanPipelineService` (`Validate`,
  `PreflightAsync` with `plan.preflight` audit, default-deny `ExecuteAsync`).
- `NOVA.App`: `AppServices.Plans` composes the pipeline with the deny-all authorizer, empty
  implementation registry and Activity; new read-only `ConsolePage` on the Console route
  shows the latest Assistant proposal with untrusted claims, preflight issues or validated
  plan summary/ordered steps/verification strategy, and the execution-gate denial
  (`authorization_policy_unavailable`, 0 attempted steps), with empty/error states and no
  approval or execution control.
- Tests: `NOVA.Core.Tests.PlanPipelineTests` (28 tests) covers the scenarios below;
  `ArchitectureBoundaryTests` adds a conversation/capability execution-reference guard.
  Total NOVA tests **245 passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests`
  133, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18).

Completion evidence:
- [x] Plan contracts, preflight validation, dependency resolver, canonical hashing,
      executor, progress, cancellation/timeout, verification and reporting implemented;
      planning remains separate from NLP and adapters.
- [x] Ordering, invalid parameters, capability/dependency/cycle validation, timeout,
      cancellation, partial failure, unknown outcome and idempotency tests pass, including
      tampered-plan/definition-change rejection, default deny, authorizer fail-closed,
      implementation gating, verification failures, privacy and concurrency.
- [x] Read-only Console inspection and deny-by-default gate verified by `winapp ui` UI
      Automation on isolated data; activity contains only counts/hashes/safe codes.
- [x] Full local pipeline **PASS** (`C:\Temp\opencode\f06-verify.log`): pack 96/96;
      Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings);
      NOVA tests **245 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E
      PASS; unsigned development MSIX publish; smoke 12/12; Pester 11/0;
      PSScriptAnalyzer 0 findings across 8 files.
- [x] Updated F06 plan/spec, `CAPABILITY_CONTRACT.md`, `SECURITY_MODEL.md`, component
      boundaries, hybrid architecture, observability, UX, test strategy, README and pack
      hashes; see evidence log.

Acceptance: **MET** - no step executes before preflight validation and authorization both
succeed, and successful outputs are verified and reported; at F06 completion the
production authorizer denied by default and no implementations were bound. Limitations:
F07 later supplied production policy, permission store and exact-plan confirmation
tokens; F08 delivered the PowerShell host (then unbound; later bound to the harmless
`host.probe.echo` probe) and F09 later bound two Windows
capabilities (`system.info.read`, `application.launch`); executor is fail-fast with no
automatic retries; no CLI surface yet (F22, decision 8 open); UI verification is
automated UI Automation rather than a human Narrator/visual pass; local JSONL activity
only.

### F07 - Authorization and confirmations (P0) - Done (2026-12-23)
Build: policy engine denying by default; permission store; confirmation UI; plan-bound
single-use approval tokens; audit decision records; least privilege and no elevation
smuggling.
Prove: allow/deny matrix, expired confirmation, changed plan hash, revoked permission,
bulk-scope and privilege tests.
Acceptance: a confirmation applies only to the exact reviewed operation and cannot be
replayed for changed parameters.

Delivered:
- `NOVA.Contracts.Authorization`: `AuthorizationContract` schema `"1"`/limits (principal
  128, permission 100, token 256, confirmation lifetime 30-900 s/default 300 s, max 256
  retained token records, preview text 400), `AuthorizationAuditRecord`/
  `PlanPolicyEvaluation`, `PermissionGrantRecord`/fail-closed `PermissionSnapshot`/
  `PermissionMutationResult`/`IPermissionStore`/`IPermissionService`, and
  `ConfirmationReversibility`/`ConfirmationValidationStatus`/`ConfirmationPreviewStep`/
  `ConfirmationPreview`/`ConfirmationGrant`/`ConfirmationIssueResult`/
  `ConfirmationValidationResult`/`IConfirmationService`. No execution members or
  process/PowerShell APIs.
- `NOVA.Core.Authorization`: `AuthorizationSyntax` (principal/permission validation,
  privilege and elevation detection, safe bounded text/codes/actors/messages, risk
  consequences), `PlanPolicyEngine` (deny-by-default validation of schema, canonical and
  definition hashes, step limits, known/non-`Restricted` risk, permission validity/
  no-privilege, principal validity, no elevation context, fresh matching permission
  snapshot, all required grants and exact-plan confirmation for every non-read-only plan;
  deterministic missing-permission reporting and structured audit record),
  `SqlitePermissionStore` (versioned SQLite schema v1 at
  `DataDirectory/authorization/permissions.db`, WAL, CHECK constraints, parameterized
  statements, transactional mutations, corrupt/unsupported/invalid fail-closed),
  `PermissionService` (declared-only non-privileged grants, filters undeclared/foreign/
  privileged stored rows, store failure/null fail-closed, safe `authorization.permission`
  activity with failure isolation), `ConfirmationService` (deterministic previews with
  target/scope/parameters/consequences/reversibility/bulk-scope disclosure; SHA-256
  token-hash-only memory store; opaque 32-byte base64url tokens; 30-900 s lifetime;
  atomic single-use consume; distinct missing/invalid/expired/replayed/plan-mismatch/
  principal-mismatch outcomes without consuming valid grants; capacity/purge; safe
  `authorization.confirmation.issue`/`validate` activity), and `PlanAuthorizer` (fresh
  permission snapshot per decision, prerequisites before token consumption, non-
  cancellation exceptions return `authorization_failed` deny, caller cancellation
  rethrown, safe `authorization.plan.decision` activity; audit failures do not alter
  decisions).
- `NOVA.App`: `AppServices` composes `Permissions` with `SqlitePermissionStore` under
  `DataDirectory/authorization`, `Confirmations` with Activity, and `Plans` with
  `PlanAuthorizer` plus empty `CapabilityImplementationRegistry`; `DenyAllPlanAuthorizer`
  remains available for fail-closed defaults. `ConsolePage` adds declared-permission
  Grant/Revoke controls for `local-user`, deterministic exact-plan review preview,
  `Confirm exact reviewed plan` issuance with expiry display and no token display, and
  one-gate-check token presentation/clearing bound to the current plan hash/principal;
  execution results show authorization reason/missing permissions and zero attempted
  steps with accessible labels.
- Tests: `NOVA.Core.Tests.AuthorizationTests` (22 tests) covers the required matrix and
  edge cases below; `ArchitectureBoundaryTests` adds authorization-contract and
  permission-layer independence guards (9 architecture tests). Total NOVA tests **269
  passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 157,
  `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18).

Completion evidence:
- [x] Policy engine, versioned SQLite permission store/service, required-permission and
      restriction checks, deterministic exact-plan confirmation previews, single-use
      expiring plan/principal-bound tokens, production authorizer and privacy-safe audit
      records implemented; unknown permissions, privileged/elevation and restricted
      operations are denied by default.
- [x] Allow/deny matrix, confirmation-required risk tiers, expired confirmation, changed
      plan hash/parameters, revoked permission, bulk-scope, privilege/elevation,
      tampered/invalid plans, store corruption/failures, replay/concurrency/capacity,
      privacy and executor integration tests pass; missing prerequisites never consume a
      valid token.
- [x] Console permission/confirmation UI verified by `winapp ui` UI Automation on
      isolated data: permission-missing denial, grant persistence, confirmation-required
      denial, exact-plan preview/issuance, single-use token consumption (`authorized`)
      and `implementation_unavailable` with 0 attempted steps; activity contains only
      plan hashes, principals, counts, codes, timestamps and risk/confirmation flags (no
      token or raw parameter content).
- [x] Full local pipeline **PASS** (`C:\Temp\opencode\f07-verify.log`): pack 96/96;
      Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings);
      NOVA tests **269 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E
      PASS; unsigned development MSIX publish; smoke 12/12; Pester 11/0; PSScriptAnalyzer
      0 findings across 8 files.
- [x] Updated F07 plan/spec, `CAPABILITY_CONTRACT.md`, `SECURITY_MODEL.md`, component
      boundaries, hybrid architecture, observability, UX, test strategy, data/memory,
      README and pack hashes; see evidence log.

Acceptance: **MET** - permissions are explicit, declared, rechecked from storage on every
decision and deny by default; confirmations apply only to the exact reviewed canonical
plan hash and principal, are single-use and expiring, and cannot be replayed for changed
parameters or bulk scope. Limitations: confirmation token hashes are in-memory only
(restart invalidates approvals); permission DB is local plaintext SQLite without
encryption/export/retention UI yet (F27/F29); privileged/credential grants are
deliberately unsupported; at F07 completion no capability implementation was bound
(F08 later delivered the PowerShell host, then unbound; F09 later bound `system.info.read`
and `application.launch`, and the 2026-12-26 Phase 4 slice bound harmless
`host.probe.echo`; other/PowerShell-backed capabilities still stop at
`implementation_unavailable`); no CLI surface yet (F22, decision 8 open); UI verification
is automated UI Automation rather than a human Narrator/visual pass; local JSONL
activity only; validated on Windows x64 build `10.0.26300` only.

### Phase 3 exit gate
- [x] F05, F06, F07 complete by Definition of Done with acceptance evidence (F05 Done
      2026-12-22; F06 Done 2026-12-23; F07 Done 2026-12-23)
- [x] Only registered, enabled, compatible capabilities resolve
- [x] No plan executes before preflight and authorization complete; verified results reported
- [x] Confirmation is exact-plan, single-use, non-replayable and expires/revokes safely
- [x] End-to-end test proves deny-by-default and exact-plan confirmation
- [x] Cross-cutting expectations recorded

**Gate status:** MET (2026-12-23) with recorded limitations - Phase 3 complete; Phase 4
(F08/F09) is next. At Phase 3 completion no production capability implementation was
bound; Phase 4 later delivered F08 (PowerShell host, then unbound) and F09 (two bound
Windows capabilities), and the 2026-12-26 Phase 4 slice bound the harmless
`host.probe.echo` PowerShell probe; all other capabilities still fail closed at
`implementation_unavailable` with 0 attempted steps.

---

## Phase 4 - Hybrid execution and Windows foundation (F08, F09)

**Status:** Complete (2026-12-26) - F08 Done (2026-12-24); F09 Done (2026-12-24); the
2026-12-26 host-probe capability binding end-to-end proof and cross-cutting review are
recorded below; gate **MET** with recorded limitations.
**Roadmap gate:** Approved PowerShell function runs; arbitrary command input is rejected;
crash/timeout tests pass.

### F08 - PowerShell automation host (P0)
Build: implement the runtime chosen in Spike A; protocol from
`docs/POWERShell_HOST_PROTOCOL.md`; module resolver; named approved function allow-list;
typed parameter binding; stream capture; structured output validation; cancellation,
timeout, worker recycle, concurrency and recovery; reviewed modules packaged as assets.
Prove: Pester module tests, host protocol tests, injection tests, worker crash, malformed
output, concurrency and timeout tests; PSScriptAnalyzer clean.
Acceptance: only named approved functions run; raw command strings are rejected;
structured results are validated.
Phase 0 note: Spike A prototype (`spikes/NOVA.Spike.PowerShell/`) and ADR-0002 are
complete - out-of-process worker default, PowerShell 7.6.11 target, measured latency/
memory, allow-list/protocol/hash rejections and cancel/timeout recycle proven; Pester
11/0 and PSScriptAnalyzer 0 findings.

Implementation (2026-12-24):
- **Contracts:** `src/NOVA.Contracts/Automation/PowerShellHostContracts.cs` defines
  bounded schema/protocol v1 constants (65,536-byte line, 32 parameters, 4096-char
  strings, 16 safe warnings, 100-300000 ms timeout, 1-8 workers, 1-128 queue, 1000-30000
  ms startup, circuit threshold 1-10/cooldown 1-300 s, 256 KiB module files, 16 KiB
  worker configuration), typed `PowerShellParameterValue`/`PowerShellInvocationRequest`
  (no raw command or script field), `PowerShellInvocationResult` with
  `OutcomeUncertain`/`IsRetrySafe`, `PowerShellHostHealth`, `IPowerShellHost` and
  optional `IPowerShellHostAuditSink`.
- **Host (`src/NOVA.PowerShell`):** `PowerShellHost` validates options and executable/
  worker/scratch paths (absolute, non-reparse, UTF-8, size/pinned hash), builds an
  integrity-checked approved module catalog (module/version/function/parameter/output
  patterns, pinned manifest/script SHA-256, exact two-file directory, manifest
  `RootModule` and blocked loading directives, static script policy tokens), and owns an
  out-of-process worker pool with counted queue (`queue_full`), idle worker reuse/
  eviction, per-invocation module hash recheck, pre-start worker hash recheck, timeout/
  cancellation process-tree kill and recycle, crash/protocol/output recovery, consecutive
  infrastructure-failure circuit breaker (`Closed/Open/HalfOpen`, `circuit_open`/
  `circuit_half_open`), bounded `GetHealth` snapshot and privacy-safe
  `powershell.invocation` audit events (module/function/status/safe error/uncertainty/
  retry/warning count only; audit failures isolated).
- **Protocol and validation:** strict length-limited UTF-8 JSON lines over stdin/stdout
  only (no network listener, stdout protocol-only, stderr drained/discarded); host
  handshake validates protocol version, module identity/version/SHA-256, `Core` edition,
  PowerShell 7 and exact configured version (default `7.6.11`). Worker validates module
  hashes/exports, strict JSON with no duplicate/extra fields, correlation format, schema
  version, module/function allowlist, typed parameter schema before invocation and emits
  one exact structured response; host validates response correlation/module/version/
  function match and host-side `PowerShellOutputValidator` enforces exactly declared
  fields, required fields, exact types and bounded string lengths (`output_invalid`
  rejects and recycles).
- **Worker hardening:** `assets/worker/NovaPowerShellWorker.ps1` clears `PSModulePath`,
  binds only declared typed parameters and calls only the allowlisted function; global
  cmdlet overrides block child-process, network, script-execution, filesystem-write and
  system-change operations (`child_process_blocked`, `network_blocked`,
  `script_execution_blocked`, `filesystem_write_blocked`, `system_change_blocked`);
  worker environment is cleared and rebuilt with only OS root variables, scratch TEMP/
  TMP, empty `PSModulePath`, telemetry opt-outs, `NOVA_PS_HOST_CONFIG` plus PowerShell
  runtime keys (`PATH`/`PATHEXT`/`PSExecutionPolicyPreference`), working directory =
  owned scratch directory; verbose/information/progress/error content is never returned,
  warnings are fixed redacted markers (`function_warning_redacted`/`warnings_truncated`),
  and function errors/policy denials use safe messages without raw input.
- **Packaged assets:** `NOVA.PowerShell.csproj` copies worker and `NovaHostProbe` assets
  to build/publish output; pinned SHA-256 values are
  `b82db94c2e1b3bafa1968d45b31823bd078a14d277f2fae795d8272d0a384de1` (worker),
  `9137cb5e1746861eb0dfa04e161cb2af1d50a5d9e3a448ab9824cef413bd0e18` (probe manifest)
  and `722ca4f96f1c190d6f5b2a76d5ea835aec4b139e4209ddeb266cca1ce1317779` (probe script).
  `NOVA.App` references `NOVA.PowerShell` for asset flow and, since 2026-12-26, composes
  `host.probe.echo` in `AppServices` through `PowerShellProbeEchoCapability` over the
  approved packaged probe module (the host is created lazily on first invocation).
- **Tests:** `tests/NOVA.PowerShell.Tests` adds 48 initial xUnit tests (protocol parse/
  serialization/line limits, catalog/output/asset validation, host options/disposal,
  documented safe messages, live probe integration: typed binding/literal script-like
  text, pre-worker injection rejection, output-schema failure and recovery, stream/error
  redaction, constrained environment/CWD, timeout/cancel/crash recycle, bounded pool peak,
  queue saturation, circuit breaker open/half-open recovery, module tampering, blocked
  child-process/network/script/filesystem policy, audit privacy) and
  `tests/PowerShell/NovaHostProbe.Tests.ps1` adds 15 Pester tests. The 2026-12-26 slice
  adds 22 xUnit tests in `PowerShellProbeEchoCapabilityTests`,
  `PowerShellProbeEchoPipelineTests` and `PowerShellProjectBoundaryTests` (70 total in
  `NOVA.PowerShell.Tests`). `eng/check-powershell.ps1` now scans `src\NOVA.PowerShell`.

Completion evidence:
- [x] Named approved functions only; raw command strings are unrepresentable and
      injection-style function names/extra parameters are rejected before any worker
      starts; structured output is validated host-side; typed parameters bind literally.
- [x] Bounded pool/queue, timeout/cancellation/crash/malformed-output recovery, worker
      recycle, circuit breaker/health, module/worker hash pins, constrained environment/
      paths, stream capture/redaction, defense-in-depth cmdlet policy blocks and
      privacy-safe audit implemented and tested.
- [x] Packaged worker/probe assets resolve from output/publish and match pinned hashes;
      tampering is rejected and idle workers are evicted.
- [x] Full local pipeline **PASS** (`C:\Temp\opencode\f08-verify.log`): pack 96/96;
      Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings);
      NOVA tests **317 passed, 0 failed** (269 prior + 48 PowerShell host); CIE **191
      passed** unmodified; Spikes A-E PASS; unsigned development MSIX publish with
      worker/module assets; smoke 12/12; Pester **26/0**; PSScriptAnalyzer 0 findings
      across 12 files.
- [x] Updated F08 plan/spec, protocol, security model, ADR-0002 addendum, decision
      register, hybrid architecture, component boundaries, observability, test strategy,
      README and pack hashes; see evidence log.

Acceptance: **MET** at the host boundary - only named approved functions run; raw command
strings are rejected; structured results are validated. Limitations: the worker runs
FullLanguage (ConstrainedLanguage blocks required JSON/collection operations) with static
policy scanning, hash pins, allowlists, typed binding and cmdlet overrides as defense in
depth, not a security sandbox; it runs with the user token and transport is stdin/stdout
JSON lines (no named-pipe transport implemented). At F08 completion no production
capability implementation or Windows adapter was bound; F09 later bound separate Windows
`system.info.read`/`application.launch` adapters and the 2026-12-26 slice bound the
harmless `host.probe.echo` probe through `PowerShellProbeEchoCapability`, so other
PowerShell-backed capabilities still stop at `implementation_unavailable`;
no CLI/UI surface (F22); packaged-runtime bundling, signing, worker asset signing and
clean-VM MSIX launch remain F29; validated on Windows x64 build `10.0.26300` only.

### F09 - C# Windows integration layer (P0) - Done (2026-12-24)
Build: adapter interfaces; app lifecycle, shell integration, system info and notification
adapters; OS capability detection; consistent typed result contracts routed through the
registry/executor.
Prove: Windows integration tests in a disposable VM, unsupported API, permission denied
and cancellation tests.
Acceptance: native operations route through registry/executor and expose consistent
result contracts.

Delivered:
- `NOVA.Contracts.Windows` (`src/NOVA.Contracts/Windows/WindowsIntegrationContracts.cs`):
  schema v1 limits/bounds (`WindowsIntegrationContract`), stable `WindowsAdapterErrorCodes`,
  `WindowsFeatureIds`, `WindowsAdapterStatus`/`WindowsAdapterOutcome` (bounded
  control-character-sanitized messages, never echoing raw paths/content/exceptions),
  typed request/result DTOs for system info, application launch, known-folder/open-folder
  shell integration and bounded notifications, versioned `OperatingSystemCapabilityReport`
  and ports (`ISystemInfoAdapter`, `IApplicationLifecycleAdapter`,
  `IShellIntegrationAdapter`, `INotificationAdapter`,
  `IOperatingSystemCapabilityDetector`). No raw command line, arguments or script
  fragments are representable.
- `src/NOVA.Windows/` (`net10.0-windows10.0.19041.0`, `TargetPlatformMinVersion
  10.0.17763.0`, references only `NOVA.Contracts`): `WindowsAdapterRules` input/path
  validation and root containment; `WindowsPlatformProbe` host adapter;
  `OperatingSystemCapabilityDetector` (non-Windows `unsupported_platform`, build below
  `10.0.17763` `unsupported_os_version`, non-x64 `unsupported_architecture`, missing
  notification API `api_unavailable`); read-only `WindowsSystemInfoAdapter`;
  `WindowsApplicationLifecycleAdapter` (existing absolute `.exe` only, no arguments,
  `UseShellExecute=false`, injectable launcher); `WindowsApplicationCatalog` (allowlist
  `notepad`, `calculator`/`calc`, `paint`/`mspaint`, `explorer`/`file explorer` to
  system/Windows directories); `WindowsShellIntegrationAdapter` + `KnownFolderResolver`
  (known user folders; open only existing directories contained in known folders,
  injectable opener); `WindowsNotificationAdapter` (escaped `XElement` toast XML,
  injectable presenter, typed unsupported/error outcomes).
- Capability bridges: `CapabilityOutcomeMapper`, `SystemInfoCapability`
  (`system.info.read` v1.0.0) and `ApplicationLaunchCapability` (`application.launch`
  v1.0.0) validate request shape/output, enforce resolved application-id match, map
  adapter statuses/error codes consistently, preserve cancellation/timeout semantics and
  report uncertain non-idempotent launch outcomes as `OutcomeUnknown`.
- `NOVA.App`: references `NOVA.Windows`; `AppServices` exposes detector/adapters/catalog
  and registers those two capability bridges in the production
  `CapabilityImplementationRegistry` (plus the lazily created F08 `host.probe.echo`
  bridge added in the 2026-12-26 Phase 4 completion slice). Authorization/confirmation
  remain deny-by-default and precede implementation lookup; all other built-in
  capabilities fail closed at `implementation_unavailable`.
- Tests: `tests/NOVA.Windows.Tests` adds 76 xUnit tests: contracts/outcome normalization
  (3), OS detection (7), system info (8), application lifecycle (9), application catalog
  (4), shell integration (8), notifications (8), capability bridges (9), plan pipeline
  integration (7: authorized read-only execution, permission denial before lookup,
  confirmation-required launch, cancellation/timeout outcomes, unbound fail-closed,
  privacy-safe activity) and architecture boundaries (4: project references, no raw
  command-line properties on contracts, pages not referencing `NOVA.Windows`,
  process/PowerShell isolation). All side-effect tests use injected fakes/launchers/
  presenters and temp directories.

Completion evidence:
- [x] Typed adapter interfaces, consistent result contracts, system info/app lifecycle/
  shell/notification adapters and OS capability detection implemented; `NOVA.Windows`
  references only `NOVA.Contracts`.
- [x] Unsupported API/platform/OS/architecture, permission denied, confirmation,
  cancellation/timeout, output validation and unknown-outcome tests pass; side-effect
  paths are bounded to allowlisted resolved executables/known folders/escaper-safe
  notifications.
- [x] Registry/executor integration tests prove authorized native operations route
  through preflight/authorization/confirmation/executor with consistent typed outputs,
  while unbound capabilities fail closed at `implementation_unavailable` with 0 attempted
  steps.
- [x] Full local pipeline **PASS** (`C:\Temp\opencode\f09-verify.log`): pack 96/96;
  Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings);
  NOVA tests **393 passed, 0 failed** (317 prior + 76 Windows); CIE **191 passed**
  unmodified; Spikes A-E PASS; unsigned development MSIX publish; Pester **26/0**;
  PSScriptAnalyzer 0 findings across 12 files. Route smoke (`eng/smoke-phase1.ps1`,
  `C:\Temp\opencode\f09-smoke.log`) **12/12** routes exited 0 with `window-loaded` and
  12 `shell.start` records.
- [x] Updated F09 plan/spec, security model, component boundaries, hybrid architecture,
  capability contract, UX, test strategy, decision register, F06/F07/F08 docs/ADR,
  README and pack hashes; see evidence log.

Acceptance: **MET** - native operations route through registry/executor and expose
consistent typed result contracts. Limitations: no disposable VM or additional OS
build/architecture was available; tests ran on the local Windows x64 build
`10.0.26300` only. Real application launch, shell open and toast presentation are not
exercised in tests (side effects injected/faked); WinRT notification presentation/
unpackaged behavior is compiled against Windows SDK projections only. Shell integration
and notification adapters are not yet bound as production capabilities; only the
harmless `host.probe.echo` probe binds PowerShell (2026-12-26); no CLI surface (F22); UI
walkthrough is automated UI Automation rather than human Narrator/visual review; local
JSONL activity only; MSIX signing/clean-VM validation remains F29.

### Phase 4 host-probe binding and cross-cutting review (2026-12-26)

**Host-probe capability binding:**
- `NOVA.Core.Capabilities.BuiltInCapabilityCatalog` adds an eighth built-in metadata entry
  `host.probe.echo` v1.0.0 (`Diagnostics`, required string `text` 1-512 chars, optional
  integer `repeat` 1-5, outputs `schemaVersion`/`text`/`repeat`/`length`, permission
  `host.probe.invoke`, `ReadOnly`, `RequiresConfirmation=false`, idempotent, cancellable,
  15 s timeout, `PowerShell` implementation kind, logical reference
  `powershell.host.probe.echo`, validated Windows x64 compatibility). No other built-in
  metadata changed.
- `src/NOVA.PowerShell/PowerShellProbeEchoCapability.cs` implements
  `ICapabilityImplementation` (`host.probe.echo` v1.0.0) over either an injected
  `IPowerShellHost` (caller-owned) or a lazy `Func<IPowerShellHost>` factory (bridge-owned
  and disposed). It accepts only the two typed parameters, binds them literally to the
  approved packaged `nova.host.probe` v1.0.0 function `Get-NovaHostProbeEcho` through
  `PowerShellInvocationRequest` (no raw command/script surface), validates correlation,
  module/version/function identity and exact echo output shape/consistency
  (`schemaVersion=1`, trimmed `text`, matching `repeat`, `length=text.Length*repeat`),
  maps rejection/failure/cancellation/timeout/uncertainty to bounded safe codes/messages
  (`invalid_request`, `powershell_host_unavailable`, `powershell_host_result_invalid`,
  `powershell_host_failed`, `host_rejected`, `host_failed`, `invocation_cancelled`,
  `invocation_timeout`), sanitizes host codes/messages and propagates caller-requested
  cancellation. Lazy host construction failure returns `Failed powershell_host_unavailable`
  so missing `pwsh` or host initialization errors never crash the app or leak diagnostics.
- `src/NOVA.App/Services/AppServices.cs` registers the bridge alongside the two F09 Windows
  bridges in the production `CapabilityImplementationRegistry`; `CreatePowerShellProbeHost`
  constructs `PowerShellHost` with the default packaged worker path, pinned worker SHA-256,
  required PowerShell `7.6.11`, and `[PowerShellHostAssets.GetPackagedProbeModule()]`.
  `MainWindow.OnClosed` calls `AppServices.ShutdownAsync()` (2 s bounded, best-effort) so
  an owned lazily created host, worker processes and scratch directory are disposed without
  blocking closure. Application startup and non-PowerShell flows do not require an
  installed or configured `pwsh`.
- `tests/NOVA.PowerShell.Tests` adds 22 tests: 12 bridge tests (7 facts + 5-case theory:
  typed success/defaults, invalid requests, correlation generation/preservation, invalid
  host identity/output shape, failure/uncertainty mapping, code/message sanitization,
  exceptions, pre/mid-invocation cancellation, lazy factory and owned-host disposal) in
  `PowerShellProbeEchoCapabilityTests.cs`; 7 Core-gated pipeline tests (deny-by-default
  grant/revoke, missing implementation fail-closed, invalid host output, host
  failures/exceptions, cancellation, missing-runtime lazy failure and live packaged probe
  end-to-end through registry/preflight/authorization/executor/verifier) in
  `PowerShellProbeEchoPipelineTests.cs`; and 3 architecture/composition tests in
  `PowerShellProjectBoundaryTests.cs`. `tests/NOVA.PowerShell.Tests.csproj` references
  `NOVA.Core` only in the test project, and `tests/NOVA.Core.Tests/CapabilityRegistryTests.cs`
  updates built-in catalog counts (8 entries, 10 registered resources after the two
  manifest fixtures, etc.).
- **Verification:** full local pipeline
  `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` **PASS**
  (`C:\Temp\opencode\f08-probe-verify.log`): pack 96/96; Debug/Release builds 0 errors and
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **417 passed, 0 failed**
  (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 159, `NOVA.PowerShell.Tests` 70,
  `NOVA.Windows.Tests` 76, `NOVA.Spike.CapabilityBoundary.Tests` 17,
  `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  unsigned development MSIX publish; Pester **26 passed, 0 failed**; PSScriptAnalyzer
  **0 findings across 12 NOVA-owned PowerShell files**. The live packaged probe test
  executed `Get-NovaHostProbeEcho` out-of-process through `PowerShellHost` and verified
  declared outputs.

**Cross-cutting expectations review (recorded for Phase 4):**
- **Spec/plan/scope:** F08/F09 feature specs and plans, ADR-0002/0003, decisions 2-3 and
  this tracker were re-read; scope is the two remaining exit-gate items (end-to-end
  approved PowerShell function execution and cross-cutting review), with no expansion into
  later capabilities or CLI/UI work.
- **Contracts/adapters/boundaries:** C#/contracts own capability metadata, plans,
  authorization, execution and verification; PowerShell remains behind the typed
  `IPowerShellHost` protocol only. `NOVA.PowerShell` references only `NOVA.Contracts`
  (plus `NOVA.Core` only in its test project); `NOVA.Core`/pages/Contracts carry no
  process/PowerShell APIs, no raw command/script surface exists, and the production host is
  created lazily only when the probe capability is invoked.
- **Tests/security:** deny-by-default policy and fresh permission checks still precede
  implementation lookup; only harmless `host.probe.echo` is newly bound, with typed
  request/output validation, bounded code/message sanitization, cancellation/uncertainty
  mapping, owned-host disposal, privacy-minimized audit (no parameters/output/tokens) and
  architecture boundary tests. Worker FullLanguage remains defense in depth, not a sandbox.
- **Observability/UI:** no new UI surface was added; activity records existing
  `powershell.invocation` audit events only, with parameters/output/diagnostics excluded.
  The Console/Capabilities pages remain inspection-only.
- **Known limitations:** validated only on local Windows x64 build `10.0.26300` with
  portable PowerShell `7.6.11` (no disposable VM, other OS builds/architectures or clean-VM
  MSIX worker launch); no CLI/UI surfacing for the probe (F22); no bundled PowerShell
  runtime/signing (F29); `host.probe.echo` is a harmless diagnostic probe, not a user
  capability; shell-integration and notification adapters remain unbound capabilities;
  real side effects are not exercised in automated tests.

### Phase 4 exit gate
- [x] F08, F09 complete by Definition of Done with acceptance evidence (F08 Done
      2026-12-24; F09 Done 2026-12-24; host-probe binding and review 2026-12-26)
- [x] Approved named PowerShell function runs end-to-end through registry/executor
- [x] Arbitrary/raw command input and injection attempts are rejected (typed protocol,
      host/worker validation and injection tests)
- [x] Worker crash, hang/timeout, malformed output and concurrency tests pass
- [x] Windows adapters route through registry/executor with consistent result contracts
- [x] ADRs record PowerShell host strategy and version/module target (ADR-0002 with F08
      addendum; decisions 2-3 resolved)
- [x] Cross-cutting expectations recorded (see the 2026-12-26 review above)

**Gate status:** MET (2026-12-26) with recorded limitations - F08 and F09 complete and the
approved harmless PowerShell probe (`host.probe.echo` -> packaged
`Get-NovaHostProbeEcho`) runs end-to-end through registry/preflight/authorization/executor
with typed output verification; other PowerShell-backed capabilities are not bound and
fail closed at `implementation_unavailable`.

---

## Phase 5 - First useful capabilities (F10, F11, F12, F13, F14)

**Status:** Not started
**Roadmap gate:** User-visible value with permission and audit controls.

### F10 - Application launcher and catalog (P1)
Build: safe Start Menu/app-registration indexing; alias resolution; candidate display;
allow-listed launch capability with confirmation rules; verify exact application selected.
Prove: resolution ambiguity, missing app, URI handling, path quoting, disabled target and
launch verification tests.
Acceptance: NOVA launches only resolved approved targets and reports the exact
application selected.

### F11 - Filesystem intelligence (P1)
Build: opt-in indexed metadata search; path canonicalization; scope grants; preview;
recycle-bin strategy; undo metadata; scoped create/copy/move/rename/delete; approved
PowerShell tasks only through the host.
Prove: traversal, symlink/reparse-point, long path, locked file, permission denial, bulk
preview and rollback tests.
Acceptance: file operations stay within approved roots and destructive actions require
explicit scope confirmation.

### F12 - System monitoring dashboard (P1)
Build: read-only CPU, memory, storage, battery and OS-health sampling adapters; refresh
scheduler; status cards; retention limits; timestamped readings.
Prove: sampling accuracy, unavailable counters, resource usage, stale data and permission
tests.
Acceptance: dashboard shows timestamped readings and never modifies system configuration.

### F13 - Process management (P1)
Build: read-only process query adapter; owner, executable and resource metadata display;
termination only with target identity validation and confirmation; protected-process
rules.
Prove: PID reuse, protected process, access denied, stale selection and process-exit race
tests.
Acceptance: read-only inspection is default; process termination cannot target ambiguous
or protected processes.

### F14 - Mathematics and calculator (P1)
Build: safe expression parser/AST with numeric types, precedence and parentheses; bounds
on input length and computation cost; no shell or evaluator escape.
Prove: precedence, division by zero, overflow, malformed expression, locale decimal and
fuzz tests.
Acceptance: expressions are parsed as math, never executed as code or passed to
PowerShell.

### Phase 5 exit gate
- [ ] F10-F14 complete by Definition of Done with acceptance evidence
- [ ] Application launch resolves and reports exact approved target only
- [ ] File operations remain in approved roots; destructive scope confirmation proven
- [ ] Monitoring dashboard is read-only and timestamped
- [ ] Process inspection is read-only by default; termination cannot hit ambiguous/protected processes
- [ ] Calculator never evaluates code or invokes PowerShell
- [ ] Capabilities are exposed in UI/CLI with permission and audit controls
- [ ] Cross-cutting expectations recorded

**Gate status:** NOT MET.

---

## Phase 6 - Personalization and UX depth (F15, F16, F24, F25, F30)

**Status:** Not started
**Roadmap gate:** User can inspect/edit/clear stored data and operate all core flows
accessibly.

### F15 - User profile and preferences (P1)
Build: explicit profile/preferences schema; settings UI; validation; defaults;
import/export; ask before retaining personal details; preferences never affect
authorization.
Prove: migration, invalid values, privacy deletion and multi-user Windows profile tests.
Acceptance: preferences are explicit, inspectable and do not affect authorization.

### F16 - Conversation and persistent memory (P1)
Build: separate session context, conversation history and user-approved durable memory;
repositories; memory provenance; review/edit/delete UI; retention controls and export.
Prove: isolation, consent, deletion, backup/restore, sensitive-data exclusion and migration
tests.
Acceptance: no durable memory is created silently; user can inspect and clear it.

### F24 - Personality and presentation (P2)
Build: response templates; tone/style settings; greetings; optional visual state machine;
affect state kept separate from core state and memory; transparent non-sentient
presentation.
Prove: tone consistency, localization, no-manipulation review and settings persistence
tests.
Acceptance: NOVA does not claim real feelings, consciousness or emotional dependence.

### F25 - Theme, accessibility and layout (P1)
Build: design tokens; theme service; layout persistence; focus order; accessible labels;
high-contrast mode; scaling; reduced motion; keyboard-first operation.
Prove: keyboard-only walkthrough, screen-reader, scaling, contrast and reduced-motion
tests.
Acceptance: all primary tasks remain usable without mouse or animation.

### F30 - Help, onboarding and capability discovery (P1)
Build: first-run tour; searchable capability catalog; contextual help; command examples;
permission and risk explanations; unavailable/needs-confirmation explanations.
Prove: help search, stale capability docs, keyboard access and unsafe-example review
tests.
Acceptance: users can discover supported actions and understand why a request is
unavailable or needs confirmation.

### Phase 6 exit gate
- [ ] F15, F16, F24, F25, F30 complete by Definition of Done with acceptance evidence
- [ ] Stored profile, memory and preferences can be inspected, edited and cleared
- [ ] No durable memory is created silently; sensitive-data exclusion proven
- [ ] Personality remains transparent and non-deceptive
- [ ] All primary tasks usable keyboard-only, with screen reader, scaling, contrast, reduced motion
- [ ] Help/onboarding/capability discovery matches actual registry and explains refusals
- [ ] Cross-cutting expectations recorded

**Gate status:** NOT MET.

---

## Phase 7 - Automation (F18, F19, F21, F22)

**Status:** Not started
**Roadmap gate:** Workflow permissions are rechecked at each run; schedules visible and
cancellable.

### F18 - Workflow automation (P2)
Build: workflow schema; builder; validation; dry-run; execution history; failure branches;
recovery points; workflows built only from registered capability steps.
Prove: graph validation, cycles, permission recheck, partial failure, cancellation and
replay tests.
Acceptance: a workflow cannot bypass capability authorization or hide side effects.

### F19 - Scheduler and triggers (P2)
Build: scheduler service; scheduled times and supported local triggers; Windows startup
integration only with consent; missed-run policy; quiet hours; disable/pause controls;
visible editable schedules.
Prove: time-zone/DST, sleep/resume, duplicate trigger, missed run, cancellation and
uninstall tests.
Acceptance: every active schedule is visible, editable and easy to disable.

### F21 - Notifications and reminders (P2)
Build: local notification service; preferences; snooze/dismiss actions; quiet hours; deep
links to activity records; minimal sensitive content; local reminders.
Prove: permission denied, duplicate, quiet hours, expired reminder and accessibility
tests.
Acceptance: notifications are user-configurable and reveal minimal sensitive content.

### F22 - Console and CLI (P2)
Build: secondary structured command parser (verbs/arguments); help, status, capability
listing and safe explicit capability invocation; no unrestricted shell; same contracts
and policy gates as the GUI; resolve decision 8 on shipping scope.
Prove: parser injection, unknown command, permission checks, cancellation and GUI/CLI
parity tests.
Acceptance: CLI uses the same contracts and policy gates as the GUI.

### Phase 7 exit gate
- [ ] F18, F19, F21, F22 complete by Definition of Done with acceptance evidence
- [ ] Workflow permissions rechecked at every run; dry-run and failure branches proven
- [ ] Active schedules visible, editable, cancellable; time-zone/DST/missed-run tested
- [ ] Notifications configurable, quiet-hours aware, minimal sensitive content
- [ ] CLI enforces identical policy/contracts and rejects raw shell escape
- [ ] Decision 8 resolved and recorded
- [ ] Cross-cutting expectations recorded

**Gate status:** NOT MET.

---

## Phase 8 - Voice and portability (F20, F27, F29)

**Status:** Not started
**Roadmap gate:** Consent/privacy validated; install/update/recovery tested in clean VM.

### F20 - Voice input and speech output (P2)
Build: provider interface; offline provider prototype (resolve decision 7); push-to-talk;
device selection; transcript review before action; speech output queue; voice uses the
same interpretation and authorization path as text; no continuous recording by default.
Prove: no-mic, noisy input, low confidence, false activation, mute, provider failure and
privacy tests.
Acceptance: voice cannot bypass confirmation and recording is not continuous by default.

### F27 - Import, export, backup and restore (P2)
Build: versioned export/import formats for settings, memories and workflows; backup
transactions; restore preview; conflict strategy; integrity checks; user-controlled
portability and recovery.
Prove: corrupt archive, incompatible version, partial restore, duplicate IDs and deletion
tests.
Acceptance: restore never silently overwrites current user data.
Phase 0 note: Spike E prototype (`spikes/NOVA.Spike.Persistence/`), 18 tests and
ADR-0004 persistence baseline are complete (SQLite migrations/WAL/transactions/parameterized
repos/verified backup and restore/fail-closed schema rejection). Production formats,
lifecycle locking, restore conflict preview/consent, retention/deletion and
encryption-at-rest remain F27/F28 deliverables; F27 stays Not started.

### F29 - Update and packaging (P2)
Build: evaluate MSIX/runtime requirements (decisions 4-5); signed package pipeline
including reviewed module assets; clean install, upgrade, rollback and uninstall; support
matrix evidence.
Prove: clean VM install, interrupted update, retained data, uninstall cleanup and
supported OS matrix tests.
Acceptance: release package installs and updates without corrupting user data; support
matrix is evidence-based.

### Phase 8 exit gate
- [ ] F20, F27, F29 complete by Definition of Done with acceptance evidence
- [ ] Voice consent/privacy validated; push-to-talk, transcript review, no bypass
- [ ] Backup/restore preview, conflict handling and integrity checks proven
- [ ] Clean-VM install/upgrade/rollback/uninstall verified on supported OS matrix
- [ ] Decisions 4, 5, 7 resolved and recorded
- [ ] Cross-cutting expectations recorded

**Gate status:** NOT MET.

---

## Phase 9 - Extensions (F23)

**Status:** Not started
**Roadmap gate:** Threat model and isolation assessment approved before third-party code
is enabled.

### F23 - Plugin and extension system (P3)
Build: start with declarative manifests and approved PowerShell module packages; define
trust, signature, compatibility and isolation model (resolve decision 6 via ADR and
threat model) before enabling third-party execution; lifecycle for install, update,
disable, uninstall and permission grants.
Prove: manifest tampering, signature/hash mismatch, permission escalation, uninstall
cleanup and sandbox-escape assessment tests.
Acceptance: plugin installation never grants privileges automatically; untrusted code is
isolated or disabled.

### Phase 9 exit gate
- [ ] F23 complete by Definition of Done with acceptance evidence
- [ ] Decision 6 resolved; threat model and isolation assessment approved before third-party code
- [ ] Plugin installation grants no privileges automatically
- [ ] Untrusted code isolated or disabled; tampering/escalation tests pass
- [ ] Cross-cutting expectations recorded

**Gate status:** NOT MET.

---

## Program Completion Declaration (entry to debugging)

**Status:** Not started
**Rule:** This declaration is made only after Phases 0-9 are complete and this entire
checklist is evidenced. It means NOVA is a complete program ready for debugging; it is
**not** a release.

- [ ] Phases 0-9 all show PASSED with linked evidence
- [ ] F01-F30 all `Done` by Definition of Done with acceptance evidence
- [ ] Open decisions 1-8 resolved by ADR/evidence or explicitly deferred with scope
- [ ] Full automated suite green from a clean build on the supported matrix: NOVA tests,
      CIE regression, Pester, PSScriptAnalyzer, architecture and security tests
- [ ] Packaged/installable artifact produced reproducibly; clean-VM install/upgrade/
      uninstall flow verified (F29)
- [ ] Docs, help, architecture, ADRs, README, feature plans and status agree with reality
- [ ] Threat model, privacy review and accessibility review signed off
- [ ] No open Blocker, Critical or High severity defect; Medium/Low triaged and recorded
- [ ] Release candidate source revision, SDK/runtime versions and environment recorded
- [ ] Program Completion Declaration signed in this tracker with date, commit and
      evidence links

**Declaration:** _Not made._

---

## Debugging Phase (D0-D9)

**Status:** Not started
**Entry:** Program Completion Declaration passed.
**Purpose:** verify the complete program on real environments, find and fix defects,
prove recovery and security boundaries, and produce a release candidate. Fixes are
scoped; every fix needs a regression test. No new feature scope during debugging without
an explicit decision recorded.

**Defect severity vocabulary:** Blocker (no workaround, data loss/security/release stop),
Critical (major function broken/security risk), High (significant function impaired),
Medium (workaround exists), Low (cosmetic/minor).

**Every defect record:** ID, severity, feature/phase, environment, repro steps, expected
vs actual, evidence/logs (redacted), fix commit, regression test, verification result.

### D0 - Debug baseline and instrumentation
- [ ] Tag/release-candidate source revision; reproducible build; symbols/debug info
- [ ] Environment matrix recorded: supported Windows versions, clean VM, standard and
      non-admin user, display scaling/accessibility settings, offline conditions
- [ ] Defect tracker/template in place with severity vocabulary
- [ ] Debug logging/export, crash capture and recovery paths verified privacy-safe
- [ ] Debug entry review: scope freeze, known limitations list, test data plan

### D1 - Automated verification sweep
- [ ] Run complete NOVA and CIE suites from clean build (Debug + Release)
- [ ] Run all PowerShell module Pester and PSScriptAnalyzer checks
- [ ] Run unit, contract, integration, UI, security/permission and performance tests
- [ ] Identify coverage gaps and add missing tests
- [ ] Detect and resolve flaky tests; quarantine with owner if unresolved
- [ ] Every failure fixed or triaged with defect record + regression test

### D2 - Install, packaging, startup and update
- [ ] Clean-VM install on every supported OS/build in the matrix
- [ ] First-run/onboarding, startup, shutdown and single-instance/secondary launch
- [ ] Upgrade, rollback, interrupted update and repair paths
- [ ] Uninstall cleanup and user-data retention/removal behaviour
- [ ] Offline startup/operation; no mandatory network/account
- [ ] Crash-at-startup and corrupt-install recovery paths

### D3 - Language, dialogue, conversation, memory and learning
- [ ] All CIE outcomes, clarification, disambiguation, negation and corrections end-to-end
- [ ] Session isolation, reset/cancel, restart/session persistence and context expiry
- [ ] Long, malformed, empty, multilingual and fuzz inputs never crash or execute
- [ ] Conversation history/reply vs proposed operation distinction verified
- [ ] Durable memory consent, inspect/edit/delete, retention and sensitive-data exclusion
- [ ] Vocabulary approval/rejection, poisoning resistance and regression corpus
- [ ] Confirm no execution path from NLP/language layer (architecture + runtime)

### D4 - Registry, planning, authorization and confirmations
- [ ] Capability manifest/registry: duplicates, disabled, incompatible versions, malicious manifests
- [ ] Plan validation, ordering, dependencies, invalid parameters and partial failure
- [ ] Deny-by-default policy matrix; permission revoke/change/timing checks
- [ ] Exact-plan confirmation, expiration, changed parameters, replay rejection, bulk scope
- [ ] No elevation smuggling; least privilege enforced
- [ ] Audit records complete, correlated and privacy-safe
- [ ] Cancellation, timeout, unknown-outcome and idempotency behaviour verified

### D5 - Hybrid execution, PowerShell host, Windows adapters and first capabilities
- [ ] Approved named PowerShell function runs; raw strings/injection rejected
- [ ] Module loading, missing module, worker crash, hang/timeout, recycle and concurrency
- [ ] Structured output schema validation and malformed output handling
- [ ] F09 Windows adapters on supported OS matrix, unsupported API and denied access
- [ ] F10 application resolution ambiguity, exact target reporting, disabled/missing app
- [ ] F11 filesystem scopes, traversal, symlink/reparse, long path, locked file, preview/undo
- [ ] F12 system readings accurate, timestamped, read-only, stale data handling
- [ ] F13 protected/ambiguous process, PID reuse, stale selection and termination tests
- [ ] F14 calculator precedence, locale, overflow, division by zero, fuzz and no-eval proof

### D6 - Personalization, accessibility, UX and help
- [ ] Keyboard-only walkthrough completes all primary tasks
- [ ] Screen-reader labels/roles/focus order verified
- [ ] Scaling, high contrast, reduced motion and theme persistence verified
- [ ] Onboarding, help search, capability catalog and permission/risk explanations accurate
- [ ] Profile/preferences/memory inspect/edit/delete verified; preferences do not affect authorization
- [ ] Personality remains transparent and non-deceptive

### D7 - Automation, scheduler, notifications, CLI and voice
- [ ] Workflow dry-run, failure branches, recovery points and per-run reauthorization
- [ ] Workflow cannot bypass capability authorization or hide side effects
- [ ] Scheduler time zones/DST, sleep/resume, missed runs, duplicate triggers, disable/pause, uninstall cleanup
- [ ] Notifications permission denied, duplicates, quiet hours, expired reminders, minimal content
- [ ] CLI parity with GUI contracts/policy; injection/unknown command/help/status/cancel tests
- [ ] Voice push-to-talk, transcript review, provider failure, no continuous recording, no confirmation bypass
- [ ] Decisions 7-8 checks (voice provider/offline quality; CLI shipping scope)

### D8 - Resilience, performance, privacy and portability
- [ ] Soak test: long-running stability, memory/handle growth, repeated sessions/workflows
- [ ] Performance: startup, interpretation latency, warm PowerShell invocation, concurrent sessions
- [ ] Corrupt DB/log/config recovery and last-known-good fallback
- [ ] Backup/restore: corrupt archive, incompatible version, conflict preview, partial restore, no silent overwrite
- [ ] Data deletion/export completeness and log/diagnostic redaction review
- [ ] Offline/network isolation check: no undisclosed network dependency
- [ ] Accessibility and performance regressions from fixes checked

### D9 - Defect closure, regression and release-candidate exit
- [ ] All Blocker, Critical and High defects closed with verified regression tests
- [ ] Medium/Low defects triaged, documented as known issues with owner/plan
- [ ] Full automated suite green from clean build on final RC
- [ ] Clean-VM install/upgrade/rollback/uninstall re-verified on final RC
- [ ] Final docs, release notes, support matrix and known limitations updated
- [ ] Release-candidate sign-off recorded with date, commit and evidence
- [ ] Release tag created (debugging phase complete)

**Debugging exit:** _Not reached._

---

## Evidence log

Chronological record of completed milestones and their evidence. Add entries for every
slice; keep commits, commands, test counts and limitations exact.

- **2026-12-20 - Baseline import (`9648b2d`).** Git repository initialized at NOVA root;
  blueprint pack (89 docs), vendored CIE in-tree, `_LEGACY/` scripts, `.gitignore` and
  `.gitattributes` committed. No tests run at this commit (blueprint baseline only).
- **2026-12-20 - CIE baseline audit (`6816f46`).** `plans/F03_cie_baseline_audit.md` added:
  CIE builds on `net8.0` with SDK 8.0.424 and 14 test projects / 191 tests pass; API,
  session, config and learning audit; doc-drift register D1-D6. Pack index/sums updated
  (89 -> 90 files).
- **2026-12-20 - F03 adapter slice (`4583f03`).** Added `NOVA.sln`, root `global.json`,
  `Directory.Build.props`, `Directory.Packages.props`, `NOVA.Contracts.Language`,
  `NOVA.Language` (CIE adapter), 57 tests and ADR-0001 (NOVA `net10.0`, CIE `net8.0`,
  WinUI matrix open). Verified: Debug build 0 errors/0 NOVA warnings; Release build 0
  errors; 57 NOVA tests pass; 191 CIE tests pass; pack 91/91 hashes match. Limitations:
  no UI/CLI exposure, no live disambiguation case, timeout/telemetry hardening absent,
  F03 not complete.
- **2026-12-20 - Progress tracker introduced (`01d016c`).** `PROGRESS.md` added at repo root;
  `README.md` and `NOVA_Blueprint_Pack/agent/AI_BUILD_RULES.md` now require reading and
  updating it for every slice; pack SHA256SUMS refreshed. No code or test changes.
- **2026-12-20 - Legacy batch static audit (committed with this tracker update).**
  Replaced preliminary `NOVA_Blueprint_Pack/docs/LEGACY_BEHAVIOR_MAP.md` with the full
  Phase 0 milestone 0.4 audit. Verified source hashes/lines/bytes (`Bot.bat` 578 lines,
  12,483 bytes, SHA-256 `1d306224...a07f`; `Bot2.bat` 1,496 lines, 35,478 bytes, SHA-256
  `bc8cef4a...452b6`; lines 1-292 identical), inventoried every label (Bot 45
  occurrences/43 unique keys; Bot2 107/103), checked every literal branch target
  (missing `Type Something` in both; missing `k` in Bot2), documented duplicates,
  malformed statements, dynamic dispatch, side effects, hard-coded resources, generated
  VBS files, dispositions and required regression tests per feature. Scripts were NOT
  executed and no generated VBS/URL was run; static-only limit recorded. Docs-only slice:
  no code/test changes, existing 57 NOVA / 191 CIE test evidence unchanged; pack
  SHA256SUMS refreshed (91/91 files). Phase 0 gate remains NOT MET; Spikes A-E, WinUI
  matrix, CI/baseline report and Phase 0 review remain.
- **2026-12-20 - Phase 0 closure slice (current `HEAD`).** Implemented Spikes A-E
  (`spikes/NOVA.Spike.PowerShell`, `NOVA.Spike.WinUI`, `NOVA.Spike.CieHarness`,
  `NOVA.Spike.CapabilityBoundary`, `NOVA.Spike.Persistence`), added 17 capability-boundary
  and 18 persistence tests and 11 Pester module tests, plus `eng/verify-pack.ps1`,
  `eng/check-powershell.ps1`, `eng/verify-phase0.ps1` and `.github/workflows/ci.yml`.
  Recorded ADR-0002 (out-of-process worker default, PowerShell 7.6.11 target), ADR-0003
  (WinUI 3 `Microsoft.WindowsAppSDK 2.7.2` on `net10.0-windows10.0.19041.0`, dotnet CLI
  workflow, unsigned self-contained MSIX 60,152,432 bytes, validated Windows x64 build
  `10.0.26300` only, Windows 10 not promised), ADR-0004 (`Microsoft.Data.Sqlite 10.0.16`
  baseline), `docs/PHASE_0_BASELINE_REPORT.md`, `docs/PHASE_0_REVIEW.md`, updated
  `docs/DECISION_REGISTER.md` (decisions 1-5 resolved, 6-8 open), F03/F08/F27 plans,
  architecture/security/test docs, README and pack index/sums (96 files, 0 mismatches).
  Final local verification: `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` exited 0
  (`PHASE 0 VERIFICATION PASS`): Debug and Release builds 0 errors/0 NOVA warnings (5
  pre-existing CIE warnings), NOVA tests **92 passed**, CIE tests **191 passed**
  (unmodified), Spike A target metrics (in-process cold 27.643 ms / warm 0.432 ms / p95
  0.550 ms / WS 95.79 MB; worker cold 1,264.69 ms / warm 1.796 ms / p95 2.591 ms / WS
  98.8 MB / private 39.81 MB; cancel/timeout 264.80-295.06 ms), Spike B Release
  build/launch exit 0 + MSIX publish, Spike C/D/E harnesses PASS, Spike E backup 13.709 ms
  / restore 11.815 ms / 32 concurrent inserts, Pester 11/0, PSScriptAnalyzer 0 findings
  across 7 files. **Phase 0 gate MET with limitations:** hosted GitHub Actions not run
  (no remote); `winapp` CLI unavailable locally; only Windows x64 build `10.0.26300`
  validated; packaged PowerShell worker launch/signing/symbol prerequisite/clean-VM
  install-update-rollback remain F29. No feature marked Done; F03 stays In progress;
  F08/F27 production work not started. Reports in ignored `artifacts/phase0/`; local log
  `C:\Temp\opencode\phase0-verify-final.log`.
- **2026-12-21 - Preflight WinUI scaffold repair (commit following `fce56bd`).**
  `fce56bd` added a root-level WinUI template (`NOVA.csproj` at repo root) that failed to
  build (`dotnet build NOVA.csproj -c Debug`: 1281 errors; default globs pulled
  `CIE/`, `src/`, `spikes/`, `tests/` into the app; TFM `net10.0-windows10.0.26100.0`
  conflicted with ADR-0003; manifest had placeholder identity, `Windows.Universal` and
  unapproved `systemAIModels`; `.vscode`/`AGENTS.md` assumed unavailable `winapp` CLI).
  Repair: moved app files and assets to `src/NOVA.App` (`NOVA.App.csproj`, root namespace
  `NOVA`, `net10.0-windows10.0.19041.0`, `TargetPlatformMinVersion` `10.0.17763.0`, x64
  `win-x64`, `Microsoft.WindowsAppSDK 2.7.2`, `Microsoft.Windows.SDK.BuildTools
  10.0.28000.3231`, `WindowsPackageType=None` + `WindowsAppSDKSelfContained=true`,
  `GenerateDocumentationFile=false`, nullable/C#14/warnings-as-errors; removed WinApp CLI
  package reference), added to `NOVA.sln` under `src`; manifest now development identity
  `NOVA.Desktop`/`CN=NOVA Development`, `Windows.Desktop` `MinVersion 10.0.17763.0` /
  `MaxVersionTested 10.0.26300.0`, `runFullTrust` only; cleaned app code/usings, added
  accessible placeholder page and `NOVA_APP_MARKER`/`NOVA_APP_AUTOCLOSE_MS` launch smoke
  hooks; `.vscode` uses C# build task + unpackaged `coreclr` launch; `AGENTS.md`/`README`
  document dotnet CLI and optional `winapp`; `eng/verify-phase0.ps1` and CI now build and
  MSIX-publish the app; updated ADR-0003 addendum, `DECISION_REGISTER.md`,
  `RELEASE_AND_PACKAGING.md` (pack 96/96 re-verified). Verified locally on Windows x64
  `10.0.26300`: `dotnet build NOVA.sln` Debug and Release 0 errors/0 NOVA warnings (5
  pre-existing CIE warnings); `dotnet test NOVA.sln -c Release --no-build` 92 passed;
  Release `NOVA.exe` and `dotnet run` launch wrote `window-loaded` and exited 0; `dotnet
  publish ... -p:WindowsPackageType=MSIX ...` produced unsigned
  `NOVA.App_1.0.0.0_x64.msix` (60,226,900 bytes, non-fatal `mspdbcmf.exe` warning);
  `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` **PASS** (local; hosted CI still
  unrun). F01 remains Not started (no navigation/routes/tests yet); F29 remains Not
  started (signing/clean-VM/packaged worker).
- **2026-12-21 - Phase 1 foundation slice (F01, F26, F28).** Added `src/NOVA.Core`
  (`Navigation`, `Settings`, `Activity` services), `NOVA.Contracts` navigation/settings/
  activity contracts, `tests/NOVA.Core.Tests` (35 tests: 6 navigation, 16 settings, 10
  activity, 3 architecture boundary) and added both projects to `NOVA.sln`. Implemented
  the WinUI shell: `Pages/ShellPage` (`NavigationView` from `RouteRegistry`, back,
  content frame, InfoBar, theme), `Pages/DashboardPage`, `Pages/ActivityPage`,
  `Pages/SettingsPage`, `Pages/PlaceholderPage`, `Services/RoutePageMap`,
  `Services/AppServices` composition root (`%LOCALAPPDATA%\NOVA\settings` and
  `activity.jsonl`, optional `NOVA_DATA_DIR` isolation hook); removed obsolete
  `MainPage`. Added `eng/smoke-phase1.ps1`. Updated F01/F26/F28 specs/plans,
  `COMPONENT_BOUNDARIES.md`, `HYBRID_ARCHITECTURE.md`, `CONFIGURATION_AND_SETTINGS.md`,
  `OBSERVABILITY_AND_DIAGNOSTICS.md`, `UX_AND_VISUAL_SYSTEM.md`, `TEST_STRATEGY.md`,
  `README.md` and pack `SHA256SUMS.txt` (96 files, 0 mismatches). Verified locally on
  Windows x64 `10.0.26300`: `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` **PASS**
  (`PHASE 0 VERIFICATION PASS`; log `C:\Temp\opencode\phase1-verify-final.log`):
  Debug/Release builds 0 errors/0 NOVA warnings (5 pre-existing CIE warnings); NOVA
  tests **127 passed** (language 57, core 35, capability boundary 17, persistence 18);
  CIE tests **191 passed** (unmodified); Spike A-E harnesses PASS; Pester 11/0;
  PSScriptAnalyzer 0 findings across 8 NOVA-owned PowerShell files; pack 96/96 verified.
  `eng/smoke-phase1.ps1`: 12/12 routes exited 0, wrote `window-loaded`, isolated data
  dir recorded 12 `shell.start` records. Release `NOVA.exe` and `dotnet run` launch
  wrote `window-loaded` and exited 0; unsigned development MSIX
  `NOVA.App_1.0.0.0_x64.msix` 60,308,907 bytes (non-fatal `mspdbcmf.exe` warning).
  Status: **F26 Done, F28 Done, F01 In progress**; Phase 1 gate remains **NOT MET**
  pending F01 manual keyboard-only, screen-reader, resize/layout and reduced-motion
  walkthroughs. Limitations: hosted GitHub Actions unrun (no remote), `winapp` CLI
  unavailable locally, no clean-VM/Windows 10/x86/ARM64 validation; settings schema v1
  is the baseline with no older migration; activity is local JSONL only with no
  encrypted-at-rest storage or remote telemetry.
- **2026-12-21 - Phase 1 completion follow-up (F01 accessibility, canonical settings
  JSON, CI pack hashes).** Remote and `winapp` CLI 0.8.0 verified available. Fixed hosted
  CI failure where Windows checkout produced CRLF and every pack hash mismatched: added
  `NOVA_Blueprint_Pack/** text eol=lf` to `.gitattributes` and verified in a fresh clone
  with `core.autocrlf=true` (`eng/verify-pack.ps1`: 96 hashes, 96 indexed, 0 mismatches).
  Fixed `NovaSettings`/`ModuleSettings` derived properties being serialized twice by
  marking them `[JsonIgnore]`; added assertions that saved JSON contains only the
  canonical `application`/`appearance`/`language`/`privacy`/`diagnostics`/`modules`
  sections. Completed F01 accessibility walkthrough with `winapp ui` 0.8.0 UI Automation
  on the validated Windows x64 host: keyboard Tab/arrow/Enter traversal and activation
  opened all 12 routes; Back returned to previous route; nav items, page buttons, Settings
  controls, Activity cards and export preview dialog exposed accessible names; window
  resized to 900x600 and 520x500 collapsed the pane to compact mode with keyboard
  Open/Close Navigation toggle and scrollable content; reduced-motion checkbox toggled
  by keyboard and persisted. Rebuilt Debug, NOVA tests **127 passed** (language 57, core
  35 including the new canonical-JSON assertions, capability boundary 17, persistence 18).
  F01 now **Done**; F26/F28 remain Done; **Phase 1 gate MET (2026-12-21)** with
  limitations (hosted CI re-run pending push of `d8e8f10` and follow-up commits; no
  clean-VM/Windows 10/x86/ARM64; schema v1 baseline; local JSONL activity only).
- **2026-12-22 - F03 completion verification (working tree based on `8c1c28a`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f03-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **141 passed, 0 failed**
  (`NOVA.Language.Tests` 61 including 4 configured-intent disambiguation tests,
  `NOVA.Core.Tests` 45 = 6 navigation + 16 settings + 10 activity + 4 architecture +
  9 language coordinator, `NOVA.Spike.CapabilityBoundary.Tests` 17,
  `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  MSIX publish produced unsigned development package (non-fatal `mspdbcmf.exe` warning);
  Pester 11/0; PSScriptAnalyzer 0 findings across 8 files. `eng/smoke-phase1.ps1`:
  12/12 routes exit 0 with `window-loaded` and 12 `shell.start` records
  (`C:\Temp\opencode\f03-smoke.log`). Assistant `winapp ui` walkthrough verified
  `open notepad` -> `ReadyForPlanning` proposal labeled NOT executed, `open an application`
  -> `NeedsClarification`/`AskForSlot`, in-session `notepad` follow-up -> `ReadyForPlanning`
  with slot `application (Application) = notepad`, and Reset -> `No conversation session
  yet.` F03 **Done**; Phase 2 gate remains **NOT MET** (F02/F04/F17 not started).
- **2026-12-22 - F04 completion verification (committed as `ed0b23f`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f04-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **151 passed, 0 failed**
  (`NOVA.Language.Tests` 64, `NOVA.Core.Tests` 52 = 6 navigation + 16 settings + 10
  activity + 4 architecture + 16 language coordinator, `NOVA.Spike.CapabilityBoundary.Tests`
  17, `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  MSIX publish produced unsigned development package (non-fatal `mspdbcmf.exe` warning);
  Pester 11/0; PSScriptAnalyzer 0 findings across 8 files. `eng/smoke-phase1.ps1`:
  12/12 routes exit 0 with `window-loaded` and 12 `shell.start` records
  (`C:\Temp\opencode\f04-smoke.log`). Assistant `winapp ui` walkthrough verified
  clarification -> `Abandon clarification` (session remains active) -> fresh
  `find report.txt` planned in same session; `set volume to loud` re-asked with
  `Validation: expected a whole number`, `075` resolved slot `level = 75`; after reset,
  `open an application` then `Correct request` with `open notepad` -> `Correction
  interpreted`/`ReadyForPlanning` proposal labeled NOT executed; Reset cleared session.
  F04 **Done**; Phase 2 gate remains **NOT MET** (F02/F17 not started).
- **2026-12-22 - F02 completion verification (working tree based on `ed0b23f`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f02-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **167 passed, 0 failed**
  (`NOVA.Language.Tests` 64, `NOVA.Core.Tests` 68 = 6 navigation + 16 settings + 10
  activity + 5 architecture + 16 language coordinator + 15 conversation,
  `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18); CIE
  **191 passed** unmodified; Spikes A-E PASS; MSIX publish produced unsigned development
  package (non-fatal `mspdbcmf.exe` warning); Pester 11/0; PSScriptAnalyzer 0 findings
  across 8 files. `eng/smoke-phase1.ps1`: 12/12 routes exit 0 with `window-loaded` and
  12 `shell.start` records (`C:\Temp\opencode\f02-smoke.log`). Assistant `winapp ui`
  walkthrough verified empty input rejected; `open an application` text-only
  clarification reply; `notepad` follow-up produced separate `Proposed operation, NOT
  executed` card; `Abandon clarification` added notice while session stayed active;
  `Correct request` with `open notepad` showed `You (explicit correction)` and proposal;
  history survived navigation to Dashboard and back; Reset cleared history. Conversation
  tests additionally prove bounded monotonic in-memory history, no durable
  transcript/memory files, privacy-safe activity with no raw input, long-input rejection,
  cancellation/timeout/failure recovery, idle expiry new-session notice, correction,
  concurrent serialization and no execution-named contract members. F02 **Done**; Phase 2
  gate remained **NOT MET** at that point (F17 not started).
- **2026-12-22 - F17 completion verification (working tree based on `a1133e7`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f17-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **195 passed, 0 failed**
  (`NOVA.Language.Tests` 77 including 13 vocabulary learning cases, `NOVA.Core.Tests` 83
  = 6 navigation + 16 settings + 10 activity + 5 architecture + 16 language coordinator
  + 15 conversation + 15 vocabulary learning, `NOVA.Spike.CapabilityBoundary.Tests` 17,
  `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  MSIX publish produced an unsigned development package (non-fatal
  `mspdbcmf.exe` warning); Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
  `eng/smoke-phase1.ps1`: 12/12 routes exit 0 with `window-loaded` and 12 `shell.start`
  records (`C:\Temp\opencode\f17-smoke.log`). Assistant `winapp ui` walkthrough on
  isolated data verified: `print my grocery list` recorded as `Suggested` stayed
  `Unknown` with no proposal; approving it produced `ReadyForPlanning` and a proposal
  card labeled NOT executed; `warp drive offline` mapped to `system.shutdown` was
  approved (plan NOT executed), rejected (returned to `Unknown`) and forgotten; empty
  phrase/input showed safe inline warnings; `Learn last correction` recorded an explicit
  correction as a suggestion; a unique phrase remained inert while suggested and became
  recognized only after approval; restarting on the same database kept approved phrases
  (`Vocabulary status: 2 approved, 2 awaiting review, 0 rejected`) and recognition; a
  separate data directory with a corrupt `vocabulary.db` opened with `Learning database
  unavailable` / "No learned phrases are active", recorded `learning.store.loadFailed`
  (`storageError`, `InvalidDataException`) and kept the shell usable. F17 **Done**;
  Phase 2 gate **MET** with recorded limitations.

- **2026-12-22 - F05 completion verification (working tree based on `12fc608`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f05-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **216 passed, 0 failed**
  (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 104 = 6 navigation + 16 settings + 10
  activity + 6 architecture + 16 language coordinator + 15 conversation + 15 vocabulary
  learning + 20 capability registry, `NOVA.Spike.CapabilityBoundary.Tests` 17,
  `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  MSIX publish produced an unsigned development package (non-fatal `mspdbcmf.exe`
  warning); Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
  `eng/smoke-phase1.ps1`: 12/12 routes exit 0 with `window-loaded` and 12 `shell.start`
  records (`C:\Temp\opencode\f05-smoke.log`). Capabilities `winapp ui` walkthrough on
  isolated data (`C:\Temp\opencode\f05-uia\`): 7 built-in + 1 accepted manifest
  (`demo.notes.list`) listed; malicious manifest (`../bad` id and path-like
  implementation reference) rejected with 2 safe diagnostics and no raw content echoed;
  filter `demo` narrowed to `demo.notes.list` showing PowerShell implementation metadata
  labeled metadata only; `Reload manifests` reported the validation warning InfoBar;
  `activity.jsonl` recorded `capabilities.registry.loaded` (counts only) and
  `capabilities.manifest.rejected` (`demo.invalid.json`, `capability.invalid_id`, count 2).
  F05 **Done**; Phase 3 in progress, gate **NOT MET** (F06/F07 not started).
- **2026-12-23 - F06 completion verification (working tree based on `19520a3`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f06-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **245 passed, 0 failed**
  (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 133 = 6 navigation + 16 settings + 10
  activity + 7 architecture + 16 language coordinator + 15 conversation + 15 vocabulary
  learning + 20 capability registry + 28 plan pipeline,
  `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18); CIE
  **191 passed** unmodified; Spikes A-E PASS; MSIX publish produced an unsigned
  development package (non-fatal `mspdbcmf.exe` warning); Pester 11/0; PSScriptAnalyzer 0
  findings across 8 files. `eng/smoke-phase1.ps1`: 12/12 routes exit 0 with
  `window-loaded` and 12 `shell.start` records (`C:\Temp\opencode\f06-smoke.log`),
  including the new Console route. Console `winapp ui` walkthrough on isolated data
  (`C:\Temp\opencode\f06-uia\`): Assistant `open notepad` produced a NOT-executed
  declarative card; Console showed the proposal and passed preflight (`plan.preflight`
  valid, plan hash, `LowImpactWrite`, confirmation required); `Check execution gate`
  showed `Execution denied` / `authorization_policy_unavailable` with 0 attempted steps
  and retry safe; `activity.jsonl` recorded privacy-minimized `plan.preflight`,
  `plan.authorization` and `plan.execution` events with no raw values. F06 **Done**
  (committed as `b9871da`); Phase 3 remained in progress, gate **NOT MET** at that point
  (F07 not started).
- **2026-12-23 - F07 completion verification (working tree based on `b9871da`).**
  Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe`
  **PASS** (`C:\Temp\opencode\f07-verify.log`): pack 96/96; Debug/Release builds 0 errors,
  0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **269 passed, 0 failed**
  (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 157 = 6 navigation + 16 settings + 10
  activity + 9 architecture + 16 language coordinator + 15 conversation + 15 vocabulary
  learning + 20 capability registry + 28 plan pipeline + 22 authorization,
  `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18); CIE
  **191 passed** unmodified; Spikes A-E PASS; MSIX publish produced an unsigned
  development package (non-fatal `mspdbcmf.exe` warning); Pester 11/0; PSScriptAnalyzer 0
  findings across 8 files. `eng/smoke-phase1.ps1`: 12/12 routes exit 0 with
  `window-loaded` and 12 `shell.start` records (`C:\Temp\opencode\f07-smoke.log`).
  Console `winapp ui` walkthrough on isolated data (`C:\Temp\opencode\f07-uia\`):
  Assistant `open notepad` produced a NOT-executed proposal; Console preflight passed
  with plan hash `4f3b0913...add087` and required `application.launch`; gate denied
  `permission_missing` (0 attempted steps); granting `application.launch` persisted in
  the SQLite permission store and recorded `authorization.permission`; gate then denied
  `confirmation_required`; creating and confirming the exact-plan review issued an
  expiring in-memory token; the single gate check consumed it (`confirmation_valid`),
  recorded `authorization.plan.decision` allowed and then `implementation_unavailable`
  with 0 attempted steps because no implementation is bound. `activity.jsonl` held only
  plan hash, safe principal, counts, codes, timestamps and risk/confirmation flags; no
  token or raw parameter content was logged. F07 **Done**; Phase 3 complete, gate
  **MET** with recorded limitations (Phase 4 / F08-F09 next).
- **2026-12-24 - F08 completion verification (working tree based on `6524c0e`).**
  Added `NOVA.Contracts.Automation` (schema v1 bounds, typed request/result/health/
  circuit DTOs, `IPowerShellHost`/audit sink, no raw command field), `src/NOVA.PowerShell`
  (`PowerShellHost`, module catalog/policy/hash validation, request/output validators,
  strict protocol parser, worker connection, pinned asset resolver), packaged worker and
  harmless 6-function `NovaHostProbe` module assets, `tests/NOVA.PowerShell.Tests`
  (48 xUnit tests) and `tests/PowerShell/NovaHostProbe.Tests.ps1` (15 Pester tests).
  `NOVA.App` references `NOVA.PowerShell` only so assets flow to output/publish;
  `AppServices` does not compose the host yet, so production plans still fail closed at
  `implementation_unavailable`. Full local pipeline `eng/verify-phase0.ps1 -WorkerPwsh
  C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` **PASS** (`C:\Temp\opencode\f08-verify.log`):
  pack 96/96; Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE
  warnings); NOVA tests **317 passed, 0 failed** (`NOVA.Language.Tests` 77,
  `NOVA.Core.Tests` 157, `NOVA.PowerShell.Tests` 48, `NOVA.Spike.CapabilityBoundary.Tests`
  17, `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  MSIX publish produced unsigned development package (non-fatal `mspdbcmf.exe` warning)
  and output contained `worker/NovaPowerShellWorker.ps1` + `modules/NovaHostProbe/*`;
  Pester **26 passed, 0 failed** (11 Spike A + 15 probe/policy); PSScriptAnalyzer **0
  findings across 12 NOVA-owned PowerShell files** (`src/NOVA.PowerShell` added to
  scan roots); pack 96/96 verified. F08 **Done** (host-level acceptance: only named
  approved functions run, raw command strings unrepresentable/rejected, structured
  results validated); Phase 4 remains **in progress / gate NOT MET** pending F09 and
  end-to-end registry/executor binding. Limitations: worker runs FullLanguage (not a
  sandbox; user token; ConstrainedLanguage blocks required JSON/collection operations)
  with static policy scans, hash pins, allowlists, typed binding and cmdlet overrides;
  stdin/stdout JSON-line transport only (no named pipe); signing/packaged-runtime/
  clean-VM validation deferred F29; validated Windows x64 `10.0.26300` only.
- **2026-12-24 - F09 completion verification (working tree based on `8e6b8c7`).**
  Added `NOVA.Contracts.Windows` (schema v1 bounds/error codes, `WindowsAdapterOutcome`,
  typed request/result DTOs, versioned OS capability report, adapter ports; no raw
  command-line fields), `src/NOVA.Windows` (`net10.0-windows10.0.19041.0`, min
  `10.0.17763.0`, references only `NOVA.Contracts`; read-only system info, allowlisted
  application catalog/lifecycle, bounded known-folder shell, escaped toast notification
  adapters, OS capability detector, outcome mapper and `system.info.read`/
  `application.launch` capability bridges), `tests/NOVA.Windows.Tests` (76 xUnit tests)
  and solution/project wiring. `NOVA.App` references `NOVA.Windows`; `AppServices`
  exposes detector/adapters/catalog and registers only the two capability bridges while
  authorization/confirmation remain deny-by-default and all other capabilities fail
  closed at `implementation_unavailable`. Full local pipeline `eng/verify-phase0.ps1
  -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` **PASS**
  (`C:\Temp\opencode\f09-verify.log`): pack 96/96; Debug/Release builds 0 errors and 0
  NOVA warnings (5 pre-existing CIE warnings); NOVA tests **393 passed, 0 failed**
  (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 157, `NOVA.PowerShell.Tests` 48,
  `NOVA.Windows.Tests` 76, `NOVA.Spike.CapabilityBoundary.Tests` 17,
  `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS;
  unsigned development MSIX publish; Pester **26 passed, 0 failed**; PSScriptAnalyzer
  **0 findings across 12 files**; pack 96/96 verified; route smoke (`eng/smoke-phase1.ps1`,
  `C:\Temp\opencode\f09-smoke.log`) 12/12 routes PASS. F09 **Done**
  (acceptance: native operations route through registry/executor with consistent typed
  result contracts); Phase 4 remains **in progress / gate NOT MET** pending PowerShell
  host capability binding and cross-cutting expectations. Limitations: validated local
  Windows x64 `10.0.26300` only (no disposable VM/other OS/architectures); side effects
  injected/faked (no real launch/toast/shell open); shell/notification adapters not yet
  bound as capabilities; F08 host unbound; F29 signing/packaged-runtime/clean-VM remain.
- **2026-12-25 - CI follow-up: deterministic LF hashes for packaged PowerShell assets.**
  Hosted run `51498877010` on `a4fe963` failed step 5 (`dotnet test NOVA.sln
  -c Release --no-build --nologo`) with 17/48 `NOVA.PowerShell.Tests` failures. The first
  failure, `Packaged_assets_exist_and_match_pinned_hashes`, showed the CI worker hash
  `913faf9d...` instead of the pinned `87d10f6e...`; all downstream failures were
  `Approved module manifest SHA-256 does not match the approved descriptor`. Root cause:
  `.gitattributes` used `* text=auto`, so the Windows runner's `core.autocrlf=true`
  checkout materialized CRLF bytes for packaged `.ps1`/`.psd1`/`.psm1` assets while the
  pins matched the LF blob bytes. Added `*.ps1`, `*.psm1` and `*.psd1` `text eol=lf`
  rules to `.gitattributes`, updated `PowerShellHostAssets` pins to the LF blob hashes
  (`b82db94c...` worker, `9137cb5e...` manifest, `722ca4f9...` script), and refreshed the
  F08 plan pins and pack `SHA256SUMS.txt`. Also hardened
  `Timeout_recycles_worker_marks_outcome_uncertain_and_recovers` by warming the worker
  before the timed invocation, because a targeted clean-worktree rerun exposed that the
  200 ms timeout did not cover cold startup and the elapsed `< 6 s` assertion was
  cold-start dependent. Verified locally in a clean detached worktree after a fresh
  checkout with `core.autocrlf=true` (assets materialized LF with no CR bytes): targeted
  `NOVA.PowerShell.Tests` **48/48 passed**; full `eng/verify-phase0.ps1
  -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` **PASS**
  (`C:\Temp\opencode\ci-fix-verify-final.log`): pack 96/96; Debug/Release builds 0 errors
  and 0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **393 passed, 0 failed**;
  CIE **191 passed** unmodified; Spikes A-E PASS; unsigned MSIX publish; Pester
  **26 passed, 0 failed**; PSScriptAnalyzer **0 findings across 12 files**. Hosted CI run
  `51792130818` on `00da282` succeeded (2026-12-25); hosted CI run `51852007102` on
  `c04ecfa` (recorded hosted CI success for the timeout fix) succeeded (2026-12-25).
- **2026-12-25 - additive whole-application interface-style UI slice (working tree based on `c04ecfa`).**
  Added the 13th `experimental` route (Experiment group) plus `NovaToken{Style}_*`
  interface-style token sets for Fluent, Neumorphism, Glassmorphism, Cyber futuristic and
  Minimal modern; validated/persisted `appearance.interfaceStyle` with legacy documents
  defaulting to Fluent; Settings and Experimental pickers; `ThemeManager` applying styles
  by merging a fresh application-level `ResourceDictionary` (canonical
  `NovaShellBackgroundBrush`, `NovaCardStyle`, `NovaPageTitleStyle`,
  `NovaSectionTitleStyle`, `NovaSecondaryTextStyle` keys) then removing the previous
  dictionary and rebuilding the shell on the active route; and `ResolveElementTheme`
  selecting a matching contrast theme for platform controls (Light for Neumorphism,
  Glassmorphism and Minimal modern; Dark for Cyber futuristic; Theme setting for Fluent).
  Fixed the runtime style-switch crash (WinUI `ResourceDictionary.set_Item` COMException
  `0x800F0902` / stowed `0xc000027b` on repeated in-place token overwrites) by giving
  each application its own merged dictionary instead of overwriting entries; canonical
  Fluent tokens renamed to `NovaTokenFluent_*`. Added `ShellNotices` so the success
  InfoBar posted when a style rebuilds the shell is displayed by the new shell instead of
  the discarded page; Settings save/reset post through the same path. The change is
  visual-only: no route/capability/authorization/execution behavior changed and CIE and
  PowerShell host assets are untouched. Verified full local pipeline
  `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` **PASS**
  (`C:\Temp\opencode\ui-verify.log`): pack 96/96; Debug/Release builds 0 errors and 0
  NOVA warnings (5 pre-existing CIE warnings); NOVA tests **395 passed, 0 failed**
  (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 159 = 6 navigation + 18 settings + 10
  activity + 9 architecture + 16 language coordinator + 15 conversation + 15 vocabulary
  learning + 20 capability registry + 28 plan pipeline + 22 authorization,
  `NOVA.PowerShell.Tests` 48, `NOVA.Windows.Tests` 76,
  `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18); CIE
  **191 passed** unmodified; Spikes A-E PASS; unsigned development MSIX publish; Pester
  **26 passed, 0 failed**; PSScriptAnalyzer **0 findings across 12 PowerShell files**.
  Route smoke `eng/smoke-phase1.ps1` (`C:\Temp\opencode\ui-smoke.log`): 13/13 routes
  exited 0, wrote `window-loaded` and recorded 13 `shell.start` events. Isolated launch
  matrix (`C:\Temp\opencode\launch-matrix\`): all 10 style × Light/Dark combinations
  exited 0 with window-loaded markers. Runtime style matrix
  (`C:\Temp\opencode\ui-style-matrix.log`): all 20 style-to-style transitions stayed
  alive and persisted the selected `interfaceStyle`. `winapp ui` flows on isolated data
  verified Experimental Fluent -> Neumorphism switch saved the style, rebuilt the shell
  and displayed `Style applied`, then navigated Assistant/Console/Capabilities/Activity/
  Settings while alive; Settings save of Cyber futuristic displayed `Settings saved`;
  Restore defaults (confirmed) restored Fluent/System and displayed `Defaults restored`;
  captured screenshots (`C:\Temp\opencode\ui-shots-Light\`,
  `C:\Temp\opencode\ui-shots-Dark\`) reviewed for contrast across all 10 style/theme
  combinations. Limitations: UI verification is automated UI Automation plus local
  screenshot review on Windows x64 `10.0.26300` (no human Narrator/high-contrast session
  and no disposable-VM/other-OS validation); experimental styles choose fixed light/dark
  contrast themes while Fluent follows the Theme setting; typography/control templates
  and layout remain Fluent; new commit and hosted CI run pending.
- **2026-12-26 - Phase 4 host-probe binding and cross-cutting review (working tree based on
  `7bbae65`).** Added the harmless built-in `host.probe.echo` v1.0.0 metadata entry
  (`Diagnostics`, required text 1-512, optional repeat 1-5, declared echo outputs,
  permission `host.probe.invoke`, read-only, no confirmation, idempotent, cancellable,
  15 s timeout, PowerShell implementation reference `powershell.host.probe.echo`) in
  `NOVA.Core.Capabilities.BuiltInCapabilityCatalog`, and the
  `NOVA.PowerShell.PowerShellProbeEchoCapability` bridge over an injected or lazily created
  `IPowerShellHost` using the approved packaged `nova.host.probe`/`Get-NovaHostProbeEcho`
  function. The bridge validates request identity/parameters, calls only the typed
  `PowerShellInvocationRequest` surface, verifies host identity and echo output fields
  (`schemaVersion`, trimmed `text`, `repeat`, `length`), sanitizes codes/messages, maps
  rejected/failed/cancelled/timed-out/uncertain outcomes safely, propagates requested
  cancellation, creates an owned host on first use and disposes only owned hosts.
  `AppServices` registers the bridge beside the two F09 Windows bridges with
  `CreatePowerShellProbeHost` using the packaged worker script, pinned worker SHA-256,
  required PowerShell `7.6.11` and packaged probe module; `MainWindow.OnClosed` performs
  bounded best-effort `AppServices.ShutdownAsync()` cleanup. Startup still does not require
  `pwsh`; missing runtime returns safe `powershell_host_unavailable`. Added
  `tests/NOVA.PowerShell.Tests` coverage (12 bridge tests, 7 Core-gated pipeline tests
  including live packaged probe end-to-end, 3 boundary/composition tests; 70 PowerShell
  tests total, **417 NOVA tests**), updated capability registry count assertions and added
  the `NOVA.Core` test reference. Full pipeline
  `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` **PASS**
  (`C:\Temp\opencode\f08-probe-verify.log`): pack 96/96; Debug/Release builds 0 errors and
  0 NOVA warnings (5 pre-existing CIE warnings); CIE **191 passed** unmodified; Spikes A-E
  PASS; unsigned development MSIX publish; Pester **26 passed, 0 failed**; PSScriptAnalyzer
  **0 findings across 12 files**. Phase 4 cross-cutting review recorded above; Phase 4
  complete and gate **MET** with recorded limitations (local Windows x64 `10.0.26300` and
  portable `7.6.11` only; FullLanguage worker is defense in depth, not a sandbox; probe is
  a harmless diagnostic; no CLI/UI for the probe or bundled/signed runtime/clean-VM F29
  validation). New commit and hosted CI run pending.
