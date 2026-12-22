# Implementation Plan - F04: Dialogue, Clarification and Context

Priority: P0
Status: **Done** (2026-12-22) - idle context expiry, explicit abandon/correction, validation-aware presentation and acceptance tests implemented and verified. See completion evidence below.
Specification: `docs/features/F04_dialogue,_clarification_and_context.md`

## Scope
Manage clarification, slot filling, ambiguity, session context and explicit user corrections.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Map CIE dialogue outcomes to UI prompts; keep session state isolated; validate slot responses; add timeout/abandon behaviour and context expiry.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Missing slot, invalid slot, ambiguous candidate, negation, question-vs-command and parallel-session tests.

## Acceptance gate
Ambiguous or incomplete requests never execute; clarification resumes the correct session.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Discovery and completion evidence (2026-12-22)

Discovery found the existing CIE dialogue layer already handled missing-slot prompts, typed-slot validation and re-asking, pending-clarification reset/cancel, question-vs-command, negation, ambiguity resolution and session isolation; NOVA's F03 adapter exposed those outcomes without enforcing idle expiry, explicit abandon or explicit correction in the application service/UI. No CIE source changes were needed.

Delivered:
- `NOVA.Contracts.Language`: added `LanguageSessionActionStatus`, `LanguageSessionActionResult`, and `SessionExpired`/`IsCorrection` on `LanguageInteractionResult`; no execution authority or execution-named members.
- `NOVA.Core.Language.LanguageInterpretationService`: added idle context expiry (`DefaultIdleTimeoutMilliseconds` 5 minutes, injectable `TimeProvider`), `SessionIdleTimeout`, `AbandonPendingAsync` (clears a pending question via `ILanguageSession.Cancel` while keeping the session usable), and `InterpretCorrectionAsync` (discards pending/clarified context and interprets corrected text fresh in the same or expired-session replacement). Audits `language.session.expired` and `language.session.abandon`, records `language.correct` for explicit correction, and keeps metadata privacy-minimized with no raw text, slots, prompts or exception messages. Timeout, cancellation and adapter failure still recycle/recover sessions.
- `NOVA.App/Pages/AssistantPage`: added validation error display for re-asked slots, live-region outcome/prompt/status updates, explicit `Correct request` and `Abandon clarification` controls, session context expiry status text, and safe failure messaging; declarative proposals remain labeled NOT executed.
- `tests/NOVA.Language.Tests/InterpretationFlowTests.cs`: added 3 adapter dialogue tests (cancel keeps session reusable, question abandons pending clarification, topic change clears stale pending context) and strengthened invalid-slot coverage; total language tests 64.
- `tests/NOVA.Core.Tests/LanguageInterpretationServiceTests.cs`: added 7 coordinator tests (context resumes within idle timeout and expires after inactivity, explicit abandon keeps session usable and is audited, explicit correction discards pending context and audits, correction after idle expiry starts new session, pre-cancelled correction/abandon, abandon with no session, abandon adapter failure recovery); total coordinator tests 16 and Core tests 52.
- Existing coverage jointly proves missing slot, invalid typed slot, ambiguity, negation, question-vs-command, parallel-session isolation, reset and follow-up resumption.

Verification (validated Windows x64 build `10.0.26300`, target PowerShell 7.6.11):
- `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` -> **PASS** (`C:\Temp\opencode\f04-verify.log`): pack 96/96; Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **151 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E PASS; unsigned MSIX publish; Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
- `eng/smoke-phase1.ps1` -> 12/12 routes exited 0 with `window-loaded` markers and 12 `shell.start` records (`C:\Temp\opencode\f04-smoke.log`).
- `winapp ui` 0.8.0 UI Automation walkthrough on isolated data: clarification prompt shown; `Abandon clarification` disabled after use and session remained active; fresh `find report.txt` resolved in the same session; `set volume to loud` re-asked with `Validation: expected a whole number` and `075` resolved with slot `level = 75`; after reset, `open an application` followed by `Correct request` with `open notepad` produced `Correction interpreted` / `ReadyForPlanning` proposal labeled NOT executed; Reset returned to no active session.

Acceptance status: **MET (2026-12-22)**. Ambiguous or incomplete requests produce no plan and never execute; clarifications, corrections and expiry are deterministic and session-scoped. Limitations: explicit correction is conversation-context-only (durable vocabulary approval remains F17); Assistant page is still an interpretation/dialogue surface rather than the full F02 history/composer; activity is local JSONL without encryption at rest; no CLI yet (F22, decision 8 open).
