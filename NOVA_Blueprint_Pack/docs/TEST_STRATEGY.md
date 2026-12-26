# Test Strategy

## Layers
- Unit: normalizers, schemas, validators, scoring adapters, policy rules and pure functions.
- Contract: C# capability DTOs and PowerShell output schemas.
- Pester: module functions, parameter validation, failure paths and side-effect boundaries.
- Integration: CIE-to-plan-to-registry-to-authorizer-to-adapter pipeline.
- Windows integration: actual supported Windows APIs, process and filesystem behaviour.
- UI: navigation, keyboard, screen-reader metadata and operation states.
- Security: injection, path traversal, privilege boundary, plugin trust and log redaction.
- Performance: startup, interpretation latency, runspace warm-up, memory and concurrent sessions.

## Test safety
Use temporary directories, disposable test processes, mock adapters and virtualized test environments. Never run destructive tests against a user's real files or machine state.

## Quality gates
No merge with failing tests, unreviewed PowerShell, missing permission tests, unversioned schema changes, or undocumented architecture changes. Record exact environment and commands for integration tests.

## Phase 0 test baseline (2026-12-20)
Environment: Windows x64 build `10.0.26300`, .NET SDKs `10.0.405` and `8.0.424`, runtimes `10.0.16` and `8.0.30`, Pester `6.3.0`, PSScriptAnalyzer `1.25.0`, target PowerShell `7.6.11`.

Commands (from repository root):

```powershell
pwsh -NoLogo -NoProfile -File eng\verify-pack.ps1
pwsh -NoLogo -NoProfile -File eng\check-powershell.ps1
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <path-to-pwsh-7.6.11>\pwsh.exe
```

Baseline results:

| Layer | Result |
|---|---|
| `dotnet test NOVA.sln -c Release` | **92 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 57, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** across 14 projects (`net8.0`), CIE unmodified |
| Pester `tests/PowerShell` | `NovaSpikeModule.Tests.ps1`: **11 passed, 0 failed** |
| PSScriptAnalyzer via `eng/check-powershell.ps1` | **0 findings** across 7 NOVA-owned PowerShell files |
| Spikes A-E harnesses | Spike A build + measurements PASS; B Release build + MSIX publish PASS (interactive launch manually verified exit 0); C, D, E harnesses PASS and write JSON reports to `artifacts/phase0/` |
| Blueprint pack | `eng/verify-pack.ps1`: 96 indexed files, 96 matching hashes, 0 mismatches |

`eng/verify-phase0.ps1` runs these checks in order (Debug/Release builds, NOVA tests, CIE tests, Spikes A-E, Pester, PSScriptAnalyzer) and is the same pipeline invoked by `.github/workflows/ci.yml`. Limitations: hosted GitHub Actions has not run because there is no remote; Spike B local launch was a separate manual probe; no clean-VM, ARM64/x86 or Windows 10 test was performed. Test safety was respected: spikes use temporary directories, mock stores and disposable workers only.

## Phase 1 test baseline (2026-12-21)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1 -ExePath src\NOVA.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NOVA.exe
pwsh -NoLogo -NoProfile -File eng\check-powershell.ps1
pwsh -NoLogo -NoProfile -File eng\verify-pack.ps1
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **127 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 57, `NOVA.Core.Tests` 35 (6 navigation, 16 settings, 10 activity, 3 architecture), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` 0.8.0 accessibility walkthrough | keyboard Tab/arrow/Enter opened all 12 routes; Back worked; accessible names present; 900x600/520x500 compact pane with keyboard toggle; reduced-motion persisted |
| `dotnet run` and Release executable launch smoke | wrote `window-loaded`, exited 0 |
| MSIX publish (unsigned development) | `NOVA.App_1.0.0.0_x64.msix` 60,308,907 bytes; non-fatal `mspdbcmf.exe` symbol warning |
| PSScriptAnalyzer via `eng/check-powershell.ps1` | **0 findings** across 8 NOVA-owned PowerShell files |
| Blueprint pack | `eng/verify-pack.ps1`: 96 indexed files, 96 matching hashes, 0 mismatches |

Limitations: accessibility walkthrough was UI Automation-driven on the validated host (human Narrator pass recommended for future visual changes); hosted GitHub Actions first run exposed a pack CRLF hash mismatch, fixed with `.gitattributes` LF pinning and verified by CRLF clone simulation; hosted run `50841600361` for `8c1c28a` completed successfully. No clean-VM/Windows 10/x86/ARM64 validation. Phase 1 route smoke is a local probe, not part of the headless CI pipeline.

## F03 test baseline (2026-12-21)
Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 10
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **141 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 61 (57 adapter/contract/mapper/architecture + 4 configured-intent disambiguation), `NOVA.Core.Tests` 45 (6 navigation, 16 settings, 10 activity, 4 architecture, 9 language coordinator), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F03 Assistant walkthrough | ready request -> `ReadyForPlanning` declarative proposal labeled NOT executed; clarification -> `NeedsClarification` / `AskForSlot`; in-session follow-up resolved; Reset cleared session |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F03 test coverage includes configured-intent live disambiguation and isolation, all six outcomes, negation, malformed/partial/duplicate configuration, session ownership/closed-session rejection, cancellation/timeout/failure recovery, concurrent requests, over-length input, privacy assertions over persisted activity JSONL, and architecture boundaries (no engine reference in contracts, no process/PowerShell/CLI in language layer, no execution-named contract members, Core independent of Language/CIE). Limitations: built-in demo domain has no overlapping intents, so disambiguation tests load declarative configuration; no CLI exists yet; UI walkthrough is UI Automation-driven.

## F04 test baseline (2026-12-22)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 12
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **151 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 64, `NOVA.Core.Tests` 52 (6 navigation, 16 settings, 10 activity, 4 architecture, 16 language coordinator), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F04 Assistant walkthrough | clarification prompt, abandon + fresh same-session request, invalid typed slot re-ask with validation message, valid retry, explicit correction and reset verified |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F04 coverage includes missing slots, invalid typed slots, ambiguity, negation, question-vs-command, follow-up in the correct session, question/topic-change abandonment of pending context, submit/cancel idempotence, idle expiry and resumption via `TimeProvider`, explicit abandon keeping the session usable, explicit correction clearing pending context, expiry before correction, adapter-failure recovery, privacy-safe activity (`language.session.expired`, `language.session.abandon`, `language.correct`, no raw text/slots/errors) and architecture boundaries. Limitations: correction does not mutate durable vocabulary (F17 owns approval and persistence); Assistant UI Automation walkthrough is automated rather than a human Narrator/visual pass; local JSONL activity only.

## F02 test baseline (2026-12-22)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 10
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **167 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 64, `NOVA.Core.Tests` 68 (6 navigation, 16 settings, 10 activity, 5 architecture, 16 language coordinator, 15 conversation), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F02 Assistant walkthrough | empty input rejected; clarification text-only reply; follow-up proposal card labeled NOT executed; abandon notice with session active; explicit correction entry + proposal; history retained across route navigation; reset cleared history |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F02 coverage includes message/history retention in memory (bounded 200-entry default, monotonic sequence, immutable snapshots, survives page navigation, cleared on reset/expiry/recycle), long-input rejection without content leakage, cancellation (pre-cancelled and mid-flight), empty/whitespace input, multiline and injection-like plain text, all six interpretation outcomes with text replies kept distinct from declarative action cards, concurrent turn serialization, explicit abandon/correction integration, timeout/adapter-failure recovery, privacy-safe activity/no durable transcript files, disposal lifecycle and architecture boundaries (no execution-named contract members; Core independent of CIE/process/PowerShell). Limitations: history is memory-only per session (durable memory is F16); progress is staged with an indeterminate bar rather than token streaming; UI verification is automated UI Automation rather than a human Narrator/visual pass; local JSONL activity only.

## F17 test baseline (2026-12-22)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 14
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **195 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 77, `NOVA.Core.Tests` 83 (6 navigation, 16 settings, 10 activity, 5 architecture, 16 language coordinator, 15 conversation, 15 vocabulary learning), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F17 Assistant walkthrough | suggested phrase inert until approved; approved phrase recognized as NOT-executed declarative proposal; reject/forget rolled recognition back; explicit correction learned; invalid input rejected; approved vocabulary and corrections survived restart; corrupt database failed closed with warning and empty vocabulary |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F17 coverage includes `Suggested`/`Observed`/`Approved`/`Rejected` transitions, repeated observations never auto-approving, changed mapping demotion and re-approval, rejected/forgotten phrases never affecting recognition, poisoning attempts (empty/over-length/malformed/unknown intents, rejected phrases cannot accumulate approval, injection-like text stored as literal data and never embedded in plans), duplicate/whitespace/case variants deduplicating, regression behavior for existing interpretations (learned phrase never overrides known intent, question, negation, past tense or conditional), required-slot intents staying text-only with clarification prompt, versioned SQLite persistence across restart, corrupt/unsupported-schema fail-closed recovery, persistence-failure in-memory warning fallback, cancellation, concurrent corrections/reviews serialization, privacy-safe activity and activity-failure isolation, no executable files (only `vocabulary.db` and SQLite sidecars), disposal and architecture boundaries. Limitations: exact-phrase matching only (no fuzzy/stemmed synonym expansion); vocabulary/correction data is stored unencrypted in local SQLite; CLI surface not yet available (F22, decision 8 open); UI walkthrough is automated UI Automation rather than a human Narrator/visual pass; local JSONL activity only.

## F05 test baseline (2026-12-22)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 10
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **216 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 77, `NOVA.Core.Tests` 104 (6 navigation, 16 settings, 10 activity, 6 architecture boundary, 16 language coordinator, 15 conversation, 15 vocabulary learning, 20 capability registry), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F05 Capabilities walkthrough | valid manifest accepted and listed; malicious manifest rejected with safe diagnostics; filter narrowed to `demo.notes.list`; `Reload manifests` surfaced diagnostic warning; implementation metadata shown as metadata-only |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F05 coverage includes built-in metadata resolution, unknown IDs and version mismatches, disabled entries, platform/min-version/architecture compatibility with injected environments, dependency availability propagation, unknown dependency rejection, dependency cycle rejection, duplicate IDs within/across manifests and against built-ins, schema/enum/unknown-field/malformed JSON rejection, oversize and invalid UTF-8 files, path traversal IDs and implementation references, non-read-only risk confirmation requirement, enabled `Restricted` rejection, invalid typed field bounds, reload atomicity and deletion, invalid manifest directory handling, privacy-minimized activity with no raw manifest content, activity failure isolation, concurrent resolve/reload, cancellation preserving prior snapshot and capability-contract no-execution-member architecture guards. Test safety uses temporary directories and fake activity services; no real capability was executed. Limitations: metadata/registry only (F06 execution and F07 authorization/confirmation are next); manifests unsigned; UI walkthrough is automated UI Automation rather than a human Narrator/visual pass; local JSONL activity only.

## F06 test baseline (2026-12-23)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 10
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **245 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 77, `NOVA.Core.Tests` 133 (6 navigation, 16 settings, 10 activity, 7 architecture boundary, 16 language coordinator, 15 conversation, 15 vocabulary learning, 20 capability registry, 28 plan pipeline), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F06 Console walkthrough | Assistant proposal inspected on Console; preflight passed with plan hash/risk/confirmation; execution gate denied by default (`authorization_policy_unavailable`, 0 attempted steps); activity recorded privacy-minimized plan events |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F06 coverage includes stable dependency ordering, canonical hash stability across parameter ordering and change with values, schema/step/identifier/parameter/capability/dependency validation without echoing raw values, language and conversation action-card mapping, authorized ordered execution with verification/progress/privacy-safe audit, deny-by-default before implementation lookup, fail-closed authorizer exceptions/null decisions, tampered-plan and capability-definition-change rejection, missing-implementation gating, partial failure, retry safety and idempotency, idempotent timeout vs non-idempotent unknown-outcome timeout, pre-cancellation and cancellation during authorization/idempotent/non-idempotent steps, unknown outcome and exception redaction, verifier rejection paths (undeclared/wrong-type/missing/throwing), verification failure after success, activity/progress failure isolation, concurrent executions and an architecture guard that conversation/capability layers do not reference execution namespaces. Test safety uses fake implementations/authorizers, temporary or in-memory activity and isolated data; no real OS capability was executed. At F06 completion limitations were: production authorizer denied all plans and no implementations were bound (F07 supplied policy/confirmations; F09 bound the first two Windows capabilities; F08 PowerShell host was later bound only to the harmless 2026-12-26 `host.probe.echo` probe); no automatic retries; UI walkthrough is automated UI Automation rather than a human Narrator/visual pass; local JSONL activity only.

## F07 test baseline (2026-12-23)
Environment: same validated Windows x64 build `10.0.26300` host.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --depth 12
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **269 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 77, `NOVA.Core.Tests` 157 (6 navigation, 16 settings, 10 activity, 9 architecture boundary, 16 language coordinator, 15 conversation, 15 vocabulary learning, 20 capability registry, 28 plan pipeline, 22 authorization), `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 12/12 routes exited 0, wrote `window-loaded`, isolated data dir contained 12 `shell.start` records |
| `winapp ui` F07 Console walkthrough | permission-missing gate denial; grant persisted; confirmation-required denial; deterministic exact-plan preview; exact-plan token issued and consumed once; authorized plan stopped at `implementation_unavailable` with 0 attempted steps; privacy-safe authorization activity |
| Pester / PSScriptAnalyzer / pack | 11 passed / 0 failed; 0 findings across 8 PowerShell files; 96/96 pack hashes verified |

F07 coverage includes the allow/deny matrix, confirmation requirement for every non-read-only risk tier, invalid/empty/oversized/tampered plans, invalid schema/hash/definition changes, unknown/restricted risk, invalid principals, failed/mismatched/stale permission snapshots, unknown/privileged permission rejection and filtering, elevation context rejection, declared-only grants, SQLite persistence/revocation, corrupt/future-schema/invalid store fail-closed behavior, store exceptions/null returns, activity privacy/isolation/cancellation, deterministic exact-plan previews with target/scope/consequences/reversibility/bulk-scope disclosure, lifetime bounds and preview matching, missing/invalid/expired/replayed/plan-mismatch/principal-mismatch handling without burning valid tokens, changed parameters and multi-step scope invalidation, bounded capacity/expiry purge, concurrent single-use consumption and plan isolation, privacy-safe confirmation activity, live revocation/replay/exact-binding, fail-closed authorizer exceptions/cancellation/audit failures, executor integration with no token consumption on prerequisite denial, and architecture guards for authorization contracts and permission-layer execution independence. Test safety uses temporary SQLite databases, fake stores/activity/clocks and fake implementations; no real OS capability was executed. Limitations: tokens are in-memory only per process; permission database is local unencrypted SQLite with no export/encryption/retention UI yet (F27/F29); privileged/credential permissions are deliberately unsupported; at F07 completion no production capability implementation was bound (F09 later bound `system.info.read` and `application.launch`; the 2026-12-26 slice bound only the harmless `host.probe.echo` PowerShell probe; other capabilities and PowerShell-backed capabilities remain unbound at `implementation_unavailable`); no CLI yet (F22); UI walkthrough is automated UI Automation rather than a human Narrator/visual pass; local JSONL activity only.

## F08 PowerShell host verification (2026-12-24)
`tests/NOVA.PowerShell.Tests` adds 48 xUnit tests across protocol parsing/serialization, module catalog/output validation, host option/validation/disposal behavior, packaged asset integrity, and live out-of-process worker integration against the harmless packaged `NovaHostProbe` module. Coverage includes approved typed binding and literal script-like strings, invalid function-name/extra-parameter rejection before any worker starts, exact output-schema validation, failure/warning/stream redaction, constrained environment/working directory, timeout/cancellation/crash recycle and recovery, bounded concurrency peak and queue saturation, circuit breaker open/half-open recovery, runtime module tampering and idle-worker eviction, blocked child-process/network/script/filesystem policy operations, duplicate/malformed handshake/response/oversized/CRLF protocol handling, safe message mapping without echo, packaged asset hash/tamper verification, and privacy-safe audit events. `tests/PowerShell/NovaHostProbe.Tests.ps1` adds 15 Pester tests (26 total with the Spike A module tests). Results on Windows x64 `10.0.26300` with portable `pwsh 7.6.11`: NOVA suite **317 passed, 0 failed** (269 prior + 48 PowerShell), CIE **191 passed** unmodified, Pester **26 passed, 0 failed**, PSScriptAnalyzer **0 findings across 12 PowerShell files**, full `eng/verify-phase0.ps1` **PASS**, and app publish output contains `worker/NovaPowerShellWorker.ps1` and `modules/NovaHostProbe/*`. Limitations: integration tests use the harmless probe module and disposable temp modules; no real user/system capability is executed; the worker is FullLanguage (not an OS sandbox); no UI/CLI walkthrough for the host yet (F22); packaged MSIX worker launch/signing/clean-VM validation remain F29.

## F09 Windows integration test baseline (2026-12-24)
Environment: same validated Windows x64 build `10.0.26300` host; .NET SDK `10.0.405`. `tests/NOVA.Windows.Tests` adds 76 xUnit tests across 10 files: contracts/outcome normalization (3), OS capability detector (7: non-Windows platform, old build, non-x64 architecture, missing notification API, x64 supported host), system info adapter (8: read-only formatting, cancellation, unsupported platform, failure, optional architecture), application lifecycle adapter (9: launch validation, invalid paths/arguments absent, cancellation, unsupported platform, launcher failure/exception redaction), application catalog (4: allowlisted aliases, unknown identifier, missing executable/directory), shell integration (8: known-folder resolution, invalid enum, containment/traversal/drive-root boundary, existing-directory-only, cancellation, unsupported platform, opener failure), notifications (8: escaped XML, length/control validation, unsupported OS/API/platform, cancellation, presenter failure redaction), capability bridges (9: success/output validation, outcome/error mapping, cancellation token semantics, resolved-application-id match, uncertain launch mapping), plan pipeline integration (7: authorized read-only execution, permission denied before lookup, confirmation-required launch, cancellation/timeout outcomes, unbound capability fail-closed, privacy-safe activity) and architecture boundaries (4: `NOVA.Windows` references, no raw command-line properties on contracts, pages do not reference `NOVA.Windows`, process/PowerShell isolation). All side-effect paths use injected fakes/launchers/presenters/temp directories; no real launch, notification, shell open, shutdown or deletion occurs.

Results: NOVA suite **393 passed, 0 failed** (317 prior + 76 Windows), CIE **191 passed** unmodified, Pester **26 passed, 0 failed**, PSScriptAnalyzer **0 findings across 12 PowerShell files**, full `eng/verify-phase0.ps1` **PASS**, unsigned development MSIX publish OK, pack 96/96. Limitations: Windows integration tests were not run in a disposable VM or on other Windows builds/architectures; only the local host was available. WinRT toast presentation/unpackaged behavior is compiled against Windows SDK projections and exercised through the injected presenter, not presented for real; real application/shell side effects are not exercised in tests. Shell integration and notifications remain adapter-only (unbound capabilities); the F08 PowerShell host was unbound at F09 completion (later bound only to the harmless `host.probe.echo` probe in the 2026-12-26 Phase 4 completion slice); UI walkthrough is automated UI Automation rather than human Narrator/visual review; local JSONL activity only.

## Experimental interface-style UI slice (2026-12-25)
Environment: same validated Windows x64 build `10.0.26300` host with portable `pwsh 7.6.11`.

Commands (from repository root):

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\smoke-phase1.ps1
winapp ui inspect -a <pid> --interactive
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

Results:

| Layer | Result |
|---|---|
| `dotnet build NOVA.sln` Debug/Release | 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings) |
| `dotnet test NOVA.sln -c Release` | **395 passed, 0 failed** (`net10.0`): `NOVA.Language.Tests` 77, `NOVA.Core.Tests` 159 (6 navigation, 18 settings, 10 activity, 9 architecture boundary, 16 language coordinator, 15 conversation, 15 vocabulary learning, 20 capability registry, 28 plan pipeline, 22 authorization), `NOVA.PowerShell.Tests` 48, `NOVA.Windows.Tests` 76, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** (`net8.0`), CIE unmodified |
| `eng/smoke-phase1.ps1` | 13/13 routes exited 0, wrote `window-loaded`, isolated data dir contained 13 `shell.start` records |
| `winapp ui` experimental style slice | Experimental radio switch Fluent -> Neumorphism persisted `interfaceStyle` and showed the shell "Style applied" InfoBar after rebuild; navigating Assistant, Console, Capabilities, Activity and Settings after the switch stayed responsive and rendered the new style (including code-behind `NovaCardStyle`/`NovaSecondaryTextStyle` lookups); Settings save of Cyber futuristic persisted and showed "Settings saved"; Restore defaults (confirmed) restored Fluent/System and showed "Defaults restored"; 10 launch combinations (5 styles x Light/Dark) exited 0 with window-loaded markers; 20 runtime style transitions all stayed alive and persisted; isolated screenshots review confirmed readable contrast for every style/theme combination |
| Pester / PSScriptAnalyzer / pack | 26 passed / 0 failed; 0 findings across 12 PowerShell files; 96/96 pack hashes verified |

Coverage includes validated `appearance.interfaceStyle` persistence, legacy settings without the property loading as Fluent, invalid style enum rejection, JSON round-trips for every style, update/reset preservation and the additive 13th route registry assertions. Test safety uses isolated `NOVA_DATA_DIR` directories and temp files only; no real capability or PowerShell operation was executed and no user data directory was touched. Limitations: style application is UI-layer and verified through automated UI Automation plus local screenshots on the validated host rather than a human Narrator/high-contrast session; fixed-palette experimental styles intentionally choose their own Light/Dark contrast theme while Fluent follows the Theme setting; experimental styles restyle tokens only (typography, control templates and layout remain Fluent); Windows x64 `10.0.26300` only.

## Phase 4 host-probe capability binding verification (2026-12-26)
Environment: Windows x64 build `10.0.26300`, .NET SDK `10.0.405`, portable `pwsh 7.6.11` for worker integration.

Commands:

```powershell
dotnet build NOVA.sln -c Debug
dotnet build NOVA.sln -c Release
dotnet test NOVA.sln -c Release --no-build
dotnet test CIE/CIE.sln
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>\pwsh.exe
```

`tests/NOVA.PowerShell.Tests` adds 22 xUnit tests (70 total in the project; `NOVA.Core` is referenced only by this test project) across:
- `PowerShellProbeEchoCapabilityTests.cs` (12 cases: 7 facts plus a 5-case invalid-correlation theory): typed echo parameter mapping/defaults, invalid capability/parameter rejection before host calls, correlation generation/preservation, host identity/output-shape rejection, failure/uncertainty status mapping, code/message sanitization, unexpected exception handling, pre- and mid-invocation cancellation, lazy factory host creation/caching/unavailable mapping and owned-vs-injected disposal/after-dispose rejection.
- `PowerShellProbeEchoPipelineTests.cs` (7 Core-gated end-to-end tests): deny-by-default permission denial then grant-and-run through preflight/authorization/executor/verifier, unbound implementation fail-closed before steps, invalid host output failure without leaked outputs, host failure/exception safe outcomes, idempotent cancellation semantics, missing `pwsh` lazy creation mapped to safe `powershell_host_unavailable`, and a live packaged `Get-NovaHostProbeEcho` invocation through `PowerShellHost` verifying declared outputs (`schemaVersion`, `text`, `repeat`, `length`).
- `PowerShellProjectBoundaryTests.cs` (3 guards): `NOVA.PowerShell` references only `NOVA.Contracts` (test project only adds `NOVA.Core` for pipeline tests), bridge uses typed `IPowerShellHost` protocol with no Core or raw command/script surface, and production `AppServices` registers the probe bridge.

`tests/NOVA.Core.Tests/CapabilityRegistryTests.cs` updates built-in catalog count assertions (8 built-in metadata entries including the harmless `host.probe.echo` diagnostic).

Results: builds 0 errors/0 NOVA warnings (5 pre-existing CIE warnings); NOVA suite **417 passed, 0 failed** (395 prior + 22 probe tests); CIE **191 passed** unmodified; Pester **26 passed, 0 failed**; PSScriptAnalyzer **0 findings across 12 PowerShell files**; full `eng/verify-phase0.ps1` **PASS** (`C:\Temp\opencode\f08-probe-verify.log`); unsigned development MSIX publish OK; pack 96/96.

Limitations: verified only on local Windows x64 `10.0.26300` with portable `pwsh 7.6.11` (no disposable VM/other OS builds/architectures); `host.probe.echo` is a harmless side-effect-free diagnostic (no real user/system operation); bridge/pipeline tests use fake hosts/stores/in-memory authorization except the live packaged probe test; lazy host is not exercised by UI Automation (no CLI/UI surface for the probe, F22); worker FullLanguage is defense in depth, not a sandbox; signing/bundled runtime/clean-VM MSIX worker launch remain F29.