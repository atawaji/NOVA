# Implementation Plan - F03: CIE Language Engine Integration

Priority: P0
Status: **Done** (2026-12-21) - contracts, CIE adapter, application coordination, Assistant interpretation UI, deterministic disambiguation case and hardening tests are implemented and verified. See completion evidence below.
Specification: `docs/features/F03_cie_language_engine_integration.md`

## Scope
Adapter around existing deterministic Custom Intent Engine; preserve its API and session isolation.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Audit archive/source; pin project/API version; create adapter and mapping for six interpretation outcomes; add intent/config bootstrap; maintain compatibility tests.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Adapter contract tests, regression corpus, multi-session concurrency, malformed config and no-side-effect tests.

## Acceptance gate
NOVA receives structured interpretations while CIE remains unable to execute OS actions.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

Discovery exit evidence (2026-12-20): `plans/F03_cie_baseline_audit.md` — CIE builds (net8.0) and 191 tests pass on the development machine; six outcomes, session isolation, config and learning states verified in source; doc-drift register D1–D6; no adapter exists yet, so the acceptance gate is not met.

### Adapter slice evidence (2026-12-20)

Delivered:
- `NOVA.sln` + root `global.json` / `Directory.Build.props` / `Directory.Packages.props`; `docs/adr/ADR-0001-nova-target-framework.md` (NOVA-owned projects on `net10.0`, CIE unchanged on `net8.0`).
- `src/NOVA.Contracts/Language/`: `ILanguageService`, `ILanguageSession`, `InterpretationEnvelope` (schema version `1`, session id, correlation id, outcome, intent, score, confidence, candidates/evidence, typed slots, dialogue move + prompt, language signals, `PlanProposal` marked unverified), intent-configuration result types, `ForeignLanguageSessionException`. Contracts project references no engine assembly.
- `src/NOVA.Language/`: `CieLanguageService` (session registry with ownership checks, cancellation pass-through, all-or-nothing intent configuration load) and `InterpretationMapper` (explicit enum mapping, plan emitted only for `ReadyForPlanning`, slot type name enriched from the resolved intent definition because CIE reports a placeholder `Text` type on some paths).
- `tests/NOVA.Language.Tests/`: 57 tests — ready-command proposal, plan/permission/risk metadata mapping, missing-slot ask + follow-up completion, invalid/placeholder typed answers re-asked, negation rejection, question/unknown/empty/fuzz input never planned, isolation between sessions and services, closed-session rejection, reset/cancel, cancellation token, configuration load success / invalid / partial / duplicate / missing file, concurrency (32 sessions), internal mapper failure paths (plan suppression, disambiguation options, every dialogue action, unknown enum), and architecture checks (no engine reference from contracts; no process/PowerShell/CLI references or execution-named members in the language layer).

Verification (from NOVA root, 2026-12-20):
- `dotnet build NOVA.sln -v q` → 0 errors, 0 warnings in NOVA-owned projects (CIE's pre-existing warnings remain).
- `dotnet build NOVA.sln -c Release` → 0 errors; warnings only from CIE projects.
- `dotnet test NOVA.sln -c Release` → 57 passed, 0 failed (net10.0).
- `dotnet test CIE/CIE.sln` → 14 projects, 191 passed, 0 failed (net8.0), unchanged after adding NOVA build config.

Acceptance status: NOVA receives structured interpretations for the six outcomes, and source/architecture tests show the language layer has no execution path. Gate **not yet marked complete** because: no UI/CLI exposure exists yet; no live disambiguation utterance has been found in the demo domain (only mapper-level coverage); timeout, telemetry and recovery hardening are not implemented.

Remaining for F03 completion: presentation/CLI exposure; a deterministic ambiguity case (or configured intents) exercised end-to-end; timeout/telemetry/privacy review; final exit evidence.

### Completion slice evidence (2026-12-21)

Delivered:
- `NOVA.Contracts.Language`: added `LanguageInteractionStatus` and `LanguageInteractionResult` (typed success/invalid-input/timeout/cancelled/failed results with safe messages, duration and session-reset flag). No execution members.
- `NOVA.Core.Language.LanguageInterpretationService`: application coordinator over `ILanguageService` + `IActivityService`. Serializes requests, creates/owns the active session, enforces a bounded 5 s default timeout (cancellation-token pass-through plus `WaitAsync` timeout), recycles the session after timeout/cancellation/failure so the next request starts clean, rejects input over 8,000 characters before invoking the engine, and records privacy-minimized activity (`category=language`, `action=language.interpret` / `language.session.reset`) with outcome, confidence level, move, follow-up flag, proposal presence, intent id, correlation id, duration and safe error type/reason only. Raw utterance text, slot values, targets and exception messages are never written to activity. `NOVA.Core` still references only `NOVA.Contracts`.
- `NOVA.Language.CieLanguageService.CreateDefault()`: factory that owns the built-in CIE demo-domain construction inside the adapter, so `NOVA.App` references `NOVA.Language` but not CIE directly.
- `NOVA.App`: `AppServices` composes the language service (`CieLanguageService.CreateDefault()` + `Activity`); `RoutePageMap` maps the Assistant route to the new `AssistantPage`. The page shows outcome, move, intent, confidence, prompts/options, slots, session/correlation ids and any declarative proposal clearly labeled "NOT executed" with untrusted permission/risk claims; it provides Interpret and Reset session actions with automation names and keyboard-reachable controls. It is an F03 interpretation preview only; F02 conversation history/composer and F04 dialogue polish remain separate features. No CLI exists yet (decision 8 open, F22 Phase 7), so CLI exposure is deferred to F22 rather than invented here.
- `tests/NOVA.Language.Tests/DisambiguationFlowTests.cs` (4 tests): configured overlapping intents (`demo.first`/`demo.second`) tie on `tune radio` -> `NeedsDisambiguation` / `Disambiguate` with two prompt options and no plan; in-session follow-up `alpha` resolves to `demo.first` / `ReadyForPlanning`; pending ambiguity is isolated per session; a negated reply rejects and clears the pending choice without a plan.
- `tests/NOVA.Core.Tests/LanguageInterpretationServiceTests.cs` (9 tests): successful interpretation audits without raw input (including secret-looking text), deterministic end-to-end disambiguation through the real CIE adapter with audit assertions and no raw input persisted, reset clears a pending clarification, 16 concurrent requests serialize with unique correlation/event ids, over-length input rejected before engine/session creation with only length logged, timeout returns typed result + recycles session + recovers with a new session, adapter failure returns a safe message without exception/input leakage + recovers, pre-cancelled token creates no session, mid-flight cancellation recycles the session. Added one architecture test proving `NOVA.Core.csproj` references neither `NOVA.Language` nor CIE.
- Privacy/security review: language activity records contain metadata only (no utterance, slot values, prompt text, targets or exception messages); `LanguageInterpretationService` only calls `ILanguageService` and `IActivityService`; language/contracts architecture tests still prove no process/PowerShell/CLI reference and no execution-named contract members; the Assistant page never invokes an execution path and explicitly labels proposals as unverified/not executed. Timeout and failure recovery are covered by tests; activity-write failure cannot break interpretation or reset.
- UI Automation check (`winapp ui` 0.8.0, validated host): launched `NOVA.exe` with isolated `NOVA_DATA_DIR` on the Assistant route, entered `open notepad` -> `Outcome: ReadyForPlanning • Move: Execute`, intent `application.open`, confidence `High (1.00)`, `Proposed operation (NOT executed)` displayed; `open an application` -> `NeedsClarification` / `AskForSlot` with prompt `Which application should I open?`; follow-up `notepad` resolved to `ReadyForPlanning` with slot `application (Application) = notepad`; Reset returned to `No conversation session yet.`

Verification (from NOVA root, 2026-12-22):
- `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` -> **PASS** (`C:\Temp\opencode\f03-verify.log`): pack 96/96, Debug and Release builds 0 errors/0 NOVA warnings (5 pre-existing CIE warnings), NOVA tests 141 passed, CIE tests 191 passed, Spikes A-E PASS, unsigned MSIX publish, Pester 11/0, PSScriptAnalyzer 0 findings across 8 files.
- `dotnet test NOVA.sln -c Release --no-build` -> **141 passed, 0 failed** (`NOVA.Language.Tests` 61, `NOVA.Core.Tests` 45, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18).
- `dotnet test CIE/CIE.sln` -> 191 passed, 0 failed (`net8.0`), CIE unmodified.
- `eng/smoke-phase1.ps1` -> 12/12 routes exit 0, marker written, 12 `shell.start` records (`C:\Temp\opencode\f03-smoke.log`).

Acceptance status: **MET (2026-12-21)**. NOVA receives typed structured interpretations for all six outcomes through the adapter, clarification and disambiguation resume only the correct session, ambiguous/incomplete/negated input never produces a plan, proposals are declarative and labeled unverified, and source/assembly architecture tests plus the UI inspection confirm no OS execution path from NLP. Known limitations: the built-in demo domain has no live ambiguity, so disambiguation is exercised via configured intents loaded through `LoadIntentConfiguration`; there is no CLI yet (F22); the Assistant page is a preview, not the full F02 conversation surface; activity remains local JSONL without encryption at rest or remote telemetry.

### Phase 0 Spike C evidence (2026-12-20)

- `spikes/NOVA.Spike.CieHarness/` is a small console harness that references actual CIE `net8.0` assemblies through the `NOVA.Language` adapter on `net10.0`. The final harness report `artifacts/phase0/spike-c-report.json` recorded two isolated sessions with distinct session IDs.
- Known intent `open notepad` produced `ReadyForPlanning` (intent `application.open`, move `Execute`, declarative proposal for capability `application.launch`, `planIsDeclarativeOnly = true`).
- Clarification `open an application` produced `NeedsClarification` / `AskForSlot` with prompt `Which application should I open?` and slot `application`; follow-up `notepad` resolved to `ReadyForPlanning` in that session only. A cross-session follow-up was rejected.
- No OS action: no new processes appeared during the harness run; `NOVA.Contracts`/`NOVA.Language` reference no process/automation assembly, and reflection checks found no execution-named member on the language contract types.
- This is Phase 0 evidence only. F03 remains **In progress**; the remaining items above are unchanged.
