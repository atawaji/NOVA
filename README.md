# NOVA

Native Windows assistant and automation environment with a deliberately hybrid
runtime: **C#/.NET owns the durable application, contracts, state, orchestration and
safety boundaries; PowerShell is a first-class automation plane**, reached only through
the NOVA PowerShell host (implemented at the runtime boundary; the approved harmless
`host.probe.echo` probe is bound lazily, while all other PowerShell-backed capabilities
remain unbound).

## Status

**Phase 0 (repository and technical validation) is complete as of 2026-12-20**, with
evidence, limitations and carried-forward work recorded in [`PROGRESS.md`](PROGRESS.md),
[`NOVA_Blueprint_Pack/docs/PHASE_0_BASELINE_REPORT.md`](NOVA_Blueprint_Pack/docs/PHASE_0_BASELINE_REPORT.md)
and [`NOVA_Blueprint_Pack/docs/PHASE_0_REVIEW.md`](NOVA_Blueprint_Pack/docs/PHASE_0_REVIEW.md).
Phase 0 delivered the CIE baseline audit, the first F03 language contracts/adapter slice,
Spikes A-E, WinUI 3 build/launch/MSIX evidence, the SQLite persistence baseline and the
CI verification pipeline.

**Phase 1 (application foundation) is complete as of 2026-12-21, gate MET with recorded
limitations.** The WinUI 3 shell at `src/NOVA.App/` hosts all 12 phase-gate routes plus
an additive Experimental route through the core navigation service, with real Dashboard,
Activity and Settings pages and accessible placeholders for later features. The
Experimental route previews and applies whole-application visual styles (Fluent,
neumorphism, glassmorphism, cyber and minimal) saved in validated settings via
`appearance.interfaceStyle`; platform controls follow a matching contrast palette, and
no route, capability or execution behavior changes. `src/NOVA.Core/` provides validated,
versioned settings with last-known-good recovery and mandatory security-policy constants
(F28 Done) and privacy-minimized JSON Lines activity with secret redaction, retention,
corrupt-line recovery, export preview/export and an Activity UI (F26 Done). F01 (shell
and navigation) is Done, including a `winapp ui` UI Automation accessibility walkthrough
(keyboard traversal/activation, accessible names, compact pane resize and reduced-motion
toggle). **F03 (CIE language engine integration) is Done as of
2026-12-21**, **F04 (dialogue, clarification and context) is Done as of 2026-12-22**
and **F02 (assistant conversation) is Done as of 2026-12-22**, and **F17 (vocabulary,
synonyms and learning) is Done as of 2026-12-22**: the Assistant route hosts a text-first
offline conversation surface backed by the CIE adapter through the application
conversation and language services, with session history, multiline composer,
progress/cancellation, timeout, idle context expiry, explicit abandon and correction,
session recovery, privacy-minimized activity and structured declarative action cards
clearly separated from text replies and labeled NOT executed. F17 adds a review-gated
"Vocabulary learning" card and SQLite-backed learned vocabulary at
`DataDirectory/learning/vocabulary.db`: only explicitly approved phrases may influence
recognition (as declarative intent hints for otherwise-unknown utterances that never
execute), while suggested, observed, rejected and forgotten phrases remain inert. Phase 2
gate is **MET** (2026-12-22) with recorded limitations.

**Phase 3 (capability and security core) is complete as of 2026-12-23, gate MET with
recorded limitations. F05 (capability registry) is Done as of 2026-12-22 and F06
(planning and execution pipeline) is Done as of 2026-12-23.** `NOVA.Contracts.Capabilities`
and `NOVA.Core.Capabilities` provide typed capability metadata, eight built-in metadata
entries (including the harmless Phase 4 `host.probe.echo` diagnostic), strict declarative manifest loading from `DataDirectory/capabilities`, immutable
snapshots, dependency/cycle and compatibility validation, and resolution of only
registered, enabled, compatible capabilities. The Capabilities route hosts a read-only
metadata browser with diagnostics and reload; it never executes or binds an
implementation. `NOVA.Contracts.Execution` and `NOVA.Core.Execution` add typed declarative
plan contracts, registry-backed preflight validation, dependency resolution, canonical
SHA-256 plan/definition hashes, and a fail-closed executor with timeout, cooperative
cancellation, progress, output verification and typed outcomes. **F07 (authorization and
confirmations) is Done as of 2026-12-23:** `NOVA.Contracts.Authorization` and
`NOVA.Core.Authorization` add a deny-by-default policy engine, validated explicit
permission grants persisted per principal in versioned SQLite at
`DataDirectory/authorization/permissions.db`, deterministic exact-plan previews and
single-use expiring confirmation tokens bound to the canonical plan hash/principal and
retained only as hashes in memory, and privacy-safe authorization audit records. The
Console route now exposes declared-permission Grant/Revoke controls and exact-plan
preview/confirmation review, presents an issued token only to one matching execution-gate
check and clears it. **F09 (C# Windows integration layer) is Done as of 2026-12-24:**
`NOVA.Contracts.Windows` defines schema v1 typed adapter contracts/outcomes and
`NOVA.Windows` implements read-only system info, allowlisted application launch
(existing `.exe`, no arguments/shell execution), bounded known-folder shell integration,
escaped local notification adapters, OS capability detection and `system.info.read` /
`application.launch` capability bridges. `AppServices` registers those two
implementations and (since 2026-12-26) the lazily created `host.probe.echo` PowerShell
probe bridge through the deny-by-default registry/authorization/executor path, so
authorized plans for those capabilities can execute while all other capabilities fail
closed at `implementation_unavailable`. **F08 (PowerShell automation host) is Done as of
2026-12-24:** the
`NOVA.PowerShell` library implements the production out-of-process `pwsh 7.6.11` worker
host with integrity-pinned module catalog, named approved function allowlist, typed
parameters, strict length-limited JSON-line protocol, host-side output-schema
validation, constrained environment/paths, defense-in-depth cmdlet policy blocks, stream
capture/redaction, bounded worker pool/queue, timeout/cancellation/crash recycle,
circuit breaker/health snapshot and privacy-safe audit, plus packaged worker and
harmless `NovaHostProbe` assets copied to app output/publish. `NOVA.App` references the
library for asset flow and composes the bridge lazily in `AppServices` only for
`host.probe.echo`; application startup does not require `pwsh`, and other capabilities
remain unbound. The code under `spikes/` is validation code only.

**Phase 4 (hybrid execution and Windows foundation) is complete as of 2026-12-26, gate
MET with recorded limitations.** The approved harmless PowerShell probe runs end-to-end
through registry/preflight/deny-by-default permission/executor/output verification using
the packaged `nova.host.probe`/`Get-NovaHostProbeEcho` function; arbitrary command text
remains unrepresentable/rejected and crash/timeout/malformed-output tests pass. Production
binds `system.info.read`, `application.launch` and `host.probe.echo`; all other built-ins
fail closed at `implementation_unavailable`.

Key limitations (details in the ADRs, baseline report and `PROGRESS.md`):

- Validated platform is limited to Windows x64 build `10.0.26300` with .NET SDK
  `10.0.405` / `8.0.424` and target PowerShell `7.6.11`. Windows 10 support is not
  promised; clean-VM, x86/ARM64 and other OS builds were not tested.
- The GitHub remote is configured; the first hosted Actions run exposed a pack CRLF hash
  mismatch, fixed by pinning `NOVA_Blueprint_Pack/**` to LF in `.gitattributes`
  (verified by a CRLF clone simulation). Hosted run `50841600361` for `8c1c28a`
  completed successfully; later commits need their own hosted run after push.
- The optional `winapp` CLI 0.8.0 is available locally and was used for the Phase 1 UI
  Automation accessibility walkthrough; builds and CI still use the proven .NET CLI
  workflow and do not depend on it.
- The MSIX is unsigned; packaged PowerShell worker launch, signing and clean-VM
  install/update validation are F29 deliverables.
- Learned vocabulary and correction evidence are stored locally in unencrypted SQLite at
  `DataDirectory/learning/vocabulary.db`; encryption at rest, export/backup and retention
  controls remain later hardening work (F27/F29/F16 where applicable). Learning matches
  exact phrases only and has no CLI surface yet.
- Capability metadata, planning and authorization are fail-closed: built-in entries and
  optional local `DataDirectory/capabilities/*.json` manifests are validated and
  browsable, plans pass registry-backed preflight and canonical hashing, and the executor
  enforces timeout, cancellation, progress and verification. Authorization now requires
  explicit validated permission grants and exact-plan single-use confirmation for
  side-effecting plans, and denies unknown/restricted/privileged/elevated cases by
  default; tokens are retained only as SHA-256 hashes in memory and are never logged.
  Production binds `system.info.read`, `application.launch` (F09 Windows adapters) and
  the harmless `host.probe.echo` PowerShell probe; all other capabilities, including
  other PowerShell-backed ones, remain unbound and stop at `implementation_unavailable`;
  manifests are unsigned until F23's trust model.
  The permission database is local plaintext SQLite without encryption-at-rest/export
  controls yet (F27/F29). Manifest compatibility uses the current runtime platform/OS
  version/architecture and a single declared capability version. There is no capability
  or plan CLI yet (F22).
- The Windows integration layer was validated on the local Windows x64 build
  `10.0.26300` only: disposable-VM, other OS build and non-x64/ARM64 validation were not
  available. Adapter tests use injected launchers/presenters and temporary directories;
  real app launch, shell open and toast presentation are not exercised in tests. Shell
  integration and notification adapters are not yet bound as production capabilities.
- The PowerShell automation host is delivered at the runtime boundary with only the
  harmless `host.probe.echo` capability bound through a lazily created host; it has no
  CLI/UI surface yet (F22), and other PowerShell-backed capabilities still stop at
  `implementation_unavailable`. The out-of-process worker runs with the
  user's token in FullLanguage because ConstrainedLanguage blocks the protocol's
  JSON/collection operations; static policy scanning, SHA-256 pins, allowlists, typed
  validation, constrained environment and global cmdlet overrides are defense in depth,
  not a security sandbox. Transport is stdin/stdout JSON lines only (no named pipe), and
  bundled/runtime-verified PowerShell deployment, asset signing and clean-VM MSIX worker
  launch remain F29.

## Repository layout

| Path | Purpose |
|---|---|
| `PROGRESS.md` | Living build tracker: phase milestones, feature status, gates, debugging milestones and evidence log. |
| `NOVA_Blueprint_Pack/` | Planning pack (product, architecture, security, 30 feature specs and plans, ADRs and Phase 0 reports). Start at its `README.md`. |
| `CIE/` | Vendored Custom Intent Engine - deterministic NLU, returns declarative plans only, never executes. Kept unchanged on `net8.0`. |
| `src/NOVA.App/` | WinUI 3 desktop shell (`net10.0-windows10.0.19041.0`, x64, unpackaged self-contained Windows App SDK; MSIX publish profile via CLI): shell navigation, Dashboard/Activity/Settings/Capabilities/Console pages, Assistant conversation surface, placeholders, `AppServices` composition root. |
| `src/NOVA.Contracts/` | Shared contracts: `Automation/` (PowerShell host schema v1 bounds, typed request/result/health/circuit DTOs, `IPowerShellHost` and privacy-safe audit sink; no raw command field), `Windows/` (Windows integration schema v1 bounds, `WindowsAdapterOutcome`, typed adapter request/result DTOs, OS capability report and adapter ports; no raw command-line fields), `Capabilities/` (capability metadata, resolution/manifest results, `ICapabilityRegistry`), `Execution/` (plan drafts/validation/validated plans, authorization/execution/verification/progress contracts and ports), `Authorization/` (permission grants/snapshots/store/service ports, exact-plan previews, single-use confirmation tokens, audit decision records), `Language/` (`ILanguageService`, `InterpretationEnvelope`, `LanguageInteractionResult`, session-action results), `Conversation/` (entry kinds, action cards, snapshots, progress), `Learning/` (review states, vocabulary/correction snapshots v1, learning results and service/adapter ports), `Navigation/`, `Settings/`, `Activity/`. References no engine or host assembly. |
| `src/NOVA.Core/` | Application services (`net10.0`): route registry/navigation, validated settings with last-known-good recovery, privacy-minimized activity/audit with redaction, retention and export, the capability registry with built-in metadata and strict declarative manifest loading, the language interpretation coordinator (timeout/cancellation/recovery, idle expiry, abandon/correction), the conversation service (session-scoped in-memory history, replies, action cards, progress), vocabulary learning (review-gated service plus versioned SQLite database), the plan pipeline (preflight validator, dependency resolver, canonical hashing, fail-closed executor and pipeline service), and authorization (deny-by-default policy engine, SQLite permission store/service, exact-plan preview/single-use expiring confirmation service and production plan authorizer). Contains no process/PowerShell APIs. |
| `src/NOVA.PowerShell/` | Production PowerShell automation host (`net10.0`, references only `NOVA.Contracts`): `PowerShellHost` with worker pool/queue, timeouts/cancellation/crash recovery, circuit breaker, health snapshot, host-side typed output validation and audit; integrity-pinned module catalog and request/protocol validators; packaged `assets/worker/NovaPowerShellWorker.ps1` and harmless `assets/modules/NovaHostProbe/*` assets copied to output/publish; `PowerShellProbeEchoCapability` bridge binding `host.probe.echo` v1.0.0 to `Get-NovaHostProbeEcho` through `IPowerShellHost` with lazy owned-host creation/disposal. No other capability or UI is bound. |
| `src/NOVA.Windows/` | Windows integration layer (`net10.0-windows10.0.19041.0`, min `10.0.17763.0`, references only `NOVA.Contracts`): read-only system info, allowlisted application lifecycle/catalog, bounded known-folder shell integration, escaped local notification adapters, OS capability detection and `system.info.read`/`application.launch` capability bridges registered in `AppServices` (alongside the lazily composed `host.probe.echo` PowerShell bridge). |
| `src/NOVA.Language/` | CIE adapter implementing `ILanguageService` and the learning store port (`CieLanguageService`, `InterpretationMapper`, `CreateDefault()`), including the approved-phrase recognition bridge; the only NOVA project referencing CIE. |
| `tests/NOVA.Core.Tests/` | Navigation, settings, activity, capability registry, plan pipeline, authorization/confirmation, language coordinator, conversation, vocabulary learning and architecture-boundary tests (159). |
| `tests/NOVA.Language.Tests/` | Contract, integration, disambiguation, failure, concurrency, dialogue/context, vocabulary learning and architecture tests (77). |
| `tests/NOVA.PowerShell.Tests/` | PowerShell host contract/protocol/catalog/output/asset validation, live out-of-process worker integration against the harmless probe module, probe capability bridge unit tests, Core-gated pipeline end-to-end tests (including live packaged probe execution) and architecture/composition boundaries (70). |
| `tests/NOVA.Windows.Tests/` | Windows integration contracts, OS capability detection, adapters (injected side-effect boundaries), bridges, registry/executor integration and architecture-boundary tests (76). |
| `spikes/NOVA.Spike.PowerShell/` | Spike A: in-process SDK vs out-of-process worker protocol prototype, worker script and allowlisted module. |
| `spikes/NOVA.Spike.WinUI/` | Spike B: minimal WinUI 3 app for Release build, local launch and MSIX publish validation. |
| `spikes/NOVA.Spike.CieHarness/` | Spike C: console harness proving CIE adapter sessions, planning and clarification without OS actions. |
| `spikes/NOVA.Spike.CapabilityBoundary/` | Spike D: plan validation, authorization, confirmation, cancellation and audit prototype. |
| `spikes/NOVA.Spike.Persistence/` | Spike E: SQLite migrations, repositories, backup/restore and schema-rejection prototype. |
| `tests/NOVA.Spike.CapabilityBoundary.Tests/` | 17 xUnit tests for the capability boundary prototype. |
| `tests/NOVA.Spike.Persistence.Tests/` | 18 xUnit tests for the persistence prototype. |
| `tests/PowerShell/` | Pester tests for the Spike A module (11 tests) and the packaged `NovaHostProbe` module/worker policy (15 tests), 26 total. |
| `eng/` | Verification scripts: `verify-pack.ps1`, `check-powershell.ps1`, `verify-phase0.ps1`, `smoke-phase1.ps1`. |
| `.github/workflows/ci.yml` | CI definition mirroring the local Phase 0 verification pipeline. |
| `_LEGACY/` | Legacy batch scripts (`Bot.bat`, `Bot2.bat`), audited statically (never executed); see `NOVA_Blueprint_Pack/docs/LEGACY_BEHAVIOR_MAP.md`. |

Key decisions live in `NOVA_Blueprint_Pack/docs/adr/` (ADR-0001 through ADR-0004) and
`NOVA_Blueprint_Pack/docs/DECISION_REGISTER.md`; the F03 baseline audit is
`NOVA_Blueprint_Pack/plans/F03_cie_baseline_audit.md` and the legacy audit is
`NOVA_Blueprint_Pack/docs/LEGACY_BEHAVIOR_MAP.md`.

## Build and test

Requirements: .NET SDK 10.0.x for NOVA (pinned by the root `global.json`) and .NET SDK
8.0.x for CIE's own solution (`CIE/global.json`). PowerShell checks used Pester `6.3.0`,
PSScriptAnalyzer `1.25.0`, and the Spike A target uses PowerShell `7.6.11`.

```powershell
dotnet build NOVA.sln
dotnet test  NOVA.sln            # NOVA tests (net10.0), 417 at time of writing

dotnet test  CIE/CIE.sln         # CIE suite (net8.0), 191 tests; CIE's global.json selects SDK 8

# Run the WinUI shell locally (unpackaged, self-contained)
dotnet run --project src\NOVA.App\NOVA.App.csproj -c Debug

# Optional launch smoke test hooks (NOVA_DATA_DIR isolates smoke data)
$env:NOVA_APP_MARKER = 'C:\Temp\opencode\nova-marker.txt'
$env:NOVA_APP_AUTOCLOSE_MS = '1200'
$env:NOVA_DATA_DIR = 'C:\Temp\opencode\nova-smoke-data'
dotnet run --project src\NOVA.App\NOVA.App.csproj -c Debug --no-build

# Local Phase 1 smoke: launch every route with an isolated data directory
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1

# Publish the unsigned development MSIX
dotnet publish src\NOVA.App\NOVA.App.csproj -c Release -r win-x64 `
  -p:WindowsPackageType=MSIX -p:WindowsAppSDKSelfContained=true `
  -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false

# Full Phase 0 pipeline (pack verify, Debug/Release builds, NOVA/CIE tests, app MSIX
# publish, Spikes A-E, Pester 26/0 and PSScriptAnalyzer 0 findings). Use a PowerShell
# 7.6.11 path for the Spike A worker comparison and set NOVA_PWSH for the host tests.
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <path-to-pwsh-7.6.11>\pwsh.exe
```

Generated Phase 0 reports and packages (`artifacts/`, `AppPackages/`, `*.msix`) are local
build evidence and are ignored by git.

## Rules of the road

- Read `PROGRESS.md` before every slice and update it before finishing; read
  `NOVA_Blueprint_Pack/agent/AI_BUILD_RULES.md` before changing code.
- Natural-language input is untrusted data. An interpretation or `PlanProposal` never
  authorises an action; only NOVA's capability registry and authorization pipeline can.
- Do not modify the CIE drop unless a change is separately justified; NOVA adapts to it.
- Every feature needs tests, updated docs and acceptance evidence before it is "done".
