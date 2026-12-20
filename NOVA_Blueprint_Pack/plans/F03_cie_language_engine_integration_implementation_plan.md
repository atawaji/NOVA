# Implementation Plan — F03: CIE Language Engine Integration

Priority: P0
Status: In progress — contracts and the CIE adapter are implemented and tested (`src/NOVA.Contracts`, `src/NOVA.Language`, `tests/NOVA.Language.Tests`); UI/CLI exposure, timeout/telemetry hardening and a live disambiguation case remain. Not complete.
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

### Phase 0 Spike C evidence (2026-12-20)

- `spikes/NOVA.Spike.CieHarness/` is a small console harness that references actual CIE `net8.0` assemblies through the `NOVA.Language` adapter on `net10.0`. The final harness report `artifacts/phase0/spike-c-report.json` recorded two isolated sessions with distinct session IDs.
- Known intent `open notepad` produced `ReadyForPlanning` (intent `application.open`, move `Execute`, declarative proposal for capability `application.launch`, `planIsDeclarativeOnly = true`).
- Clarification `open an application` produced `NeedsClarification` / `AskForSlot` with prompt `Which application should I open?` and slot `application`; follow-up `notepad` resolved to `ReadyForPlanning` in that session only. A cross-session follow-up was rejected.
- No OS action: no new processes appeared during the harness run; `NOVA.Contracts`/`NOVA.Language` reference no process/automation assembly, and reflection checks found no execution-named member on the language contract types.
- This is Phase 0 evidence only. F03 remains **In progress**; the remaining items above are unchanged.
