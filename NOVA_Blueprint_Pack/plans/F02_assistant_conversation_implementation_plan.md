# Implementation Plan - F02: Assistant Conversation

Priority: P0
Status: **Done** (2026-12-22) - offline conversation service, bounded in-memory session history, composer/progress/cancellation UI, structured NOT-executed action cards and acceptance tests implemented and verified. See completion evidence below.
Specification: `docs/features/F02_assistant_conversation.md`

## Scope
Text-first conversation surface with session history, input composer, streaming/progress status, cancellation and structured action cards.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Create conversation models/repository, message composer, session service, interpretation status panel and response renderer. Connect to CIE only through F03/F04.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Message persistence tests, long-input tests, cancellation, empty input, multiline and UI accessibility.

## Acceptance gate
Conversation works offline and clearly distinguishes text replies from proposed operations.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Discovery and completion evidence (2026-12-22)

Discovery found the F03/F04 language stack already provided deterministic offline interpretation, clarification/context handling, session controls, privacy-minimized activity and a preview-only Assistant page, but there were no conversation history/action-card contracts, no conversation service owning a session transcript, no composer/progress/cancellation flow and no F02 tests. CIE needed no changes and is reached only through the existing application language coordinator.

Delivered:
- `NOVA.Contracts.Conversation.ConversationContracts`: entry kinds distinguishing `UserMessage`, `AssistantReply`, `ProposedOperation` and `Notice`; display-only `ConversationActionCard`/`ConversationActionStep` records with untrusted claims named as claimed; immutable `ConversationSnapshot`; staged `ConversationProgress`; `ConversationTurnResult`/`ConversationControlResult`. No execution members or engine/OS references.
- `NOVA.Core.Conversation.ConversationResponseBuilder`: pure translation from `InterpretationEnvelope` outcomes to plain assistant text replies and structured declarative action cards; only `ReadyForPlanning` with a proposal emits a card, and every other outcome stays text-only with "No operation was proposed."
- `NOVA.Core.Conversation.ConversationService`: serialized turns over `LanguageInterpretationService`, progress stages (`Preparing`, `Interpreting`, `Completed`), cancellation/timeout/failure/reset/expiry handling, explicit abandon notice without ending the session, correction marker, and bounded (default 200), monotonic, session-scoped in-memory history that is never durable storage. No new activity event category; underlying language activity stays privacy-minimized.
- `NOVA.App/Services/AppServices` + `NOVA.App/Pages/AssistantPage`: composed `ConversationService`; rebuilt Assistant page into a scrollable text-first conversation surface with history region, multiline composer, Send, Cancel, Correct request, Abandon clarification, Reset session, progress panel, InfoBar feedback, role-labeled history entries, distinct NOT-executed action cards including step/parameter/claim details, accessible names and polite live status.
- Tests: `tests/NOVA.Core.Tests/ConversationServiceTests.cs` adds 15 tests covering offline ready turn reply + action card + progress, clarification/follow-up, empty/whitespace/multiline/injection-like text, over-length rejection without content leakage, mid-flight and pre-cancelled turns, adapter-failure and timeout recovery clearing history, bounded monotonic history with no durable files, idle expiry notice/new session, abandon/reset, explicit correction, non-ready text-only outcomes, concurrent serialization, privacy-safe activity and constructor/disposal lifecycle. `ArchitectureBoundaryTests` adds a conversation-contract no-execution-member check.
- Existing F03/F04 adapter and coordinator tests remain green and cover all six interpretation outcomes, ambiguity, session isolation, timeout, idle expiry and privacy-safe logs.

Verification (validated Windows x64 build `10.0.26300`, target PowerShell 7.6.11):
- `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` -> **PASS** (`C:\Temp\opencode\f02-verify.log`): pack 96/96; Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **167 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E PASS; unsigned MSIX publish; Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
- `eng/smoke-phase1.ps1` -> 12/12 routes exited 0 with `window-loaded` markers and 12 `shell.start` records (`C:\Temp\opencode\f02-smoke.log`).
- `winapp ui` 0.8.0 UI Automation walkthrough on isolated data: empty Send was rejected with "Enter a message"; `open an application` produced a text-only clarification reply; `notepad` follow-up produced a separate `Proposed operation, NOT executed` action card while text reply stayed distinct; `open an application` then `Abandon clarification` added a session notice and kept the session active; `open an application` then `Correct request` with `open notepad` showed `You (explicit correction)` and a proposal card; history survived navigating to Dashboard and back to Assistant; `Reset session` cleared history to "No conversation history yet."

Acceptance status: **MET (2026-12-22)**. Conversation works offline through the deterministic CIE adapter and text replies are structurally and visually distinct from proposed operations, which remain declarative and NOT executed. Limitations: progress is staged with an indeterminate bar, not token streaming; conversation history is in-memory/session-scoped only (durable memory remains F16); no CLI yet (F22, decision 8 open); activity is local JSONL only.
