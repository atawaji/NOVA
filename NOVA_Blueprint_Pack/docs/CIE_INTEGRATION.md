# Custom Intent Engine (CIE) Integration Specification

## Preserve the existing engine
The supplied `Custom_Intent_Engine_Fixed.zip` describes a deterministic .NET engine that normalizes text, tokenizes, extracts entities, recognizes/scorers intents, manages dialogue and returns declarative plans. It explicitly does not execute OS actions. This is the desired separation.

## Known public surface from supplied README
`IIntentEngine` creates isolated conversation sessions, interprets input, registers intents/entity types, adds synonyms, exposes options/intents/learning/diagnostics. Outcomes include Unknown, Recognized, NeedsClarification, NeedsDisambiguation, ReadyForPlanning and Rejected.

## Integration pattern
NOVA.Language references CIE contracts through a thin adapter. The adapter converts NOVA conversation requests into CIE calls and maps results into NOVA `InterpretationEnvelope`. The CIE plan is treated as a proposal. NOVA validates capability IDs, parameter schemas, permissions, risk, target scope and confirmation requirements before execution.

## Required audit before integration
- Inspect actual source, project targets, package references and tests.
- Verify public API against compiled implementation; README is not sufficient.
- Identify whether archive targets .NET 8 and assess multi-targeting or upgrade path.
- Review session isolation and concurrency tests.
- Review JSON configuration loading and all-or-nothing behaviour.
- Review learning store states: Suggested, Observed, Approved, Rejected.
- Review pattern grammar and entity validation.
- Establish baseline build/test results on the actual development machine.

## Non-goals
Do not fork or rewrite the NLP engine as the first step. Do not add Windows API or PowerShell execution into CIE. Do not let learned phrases automatically gain privileges.

## Acceptance
A NOVA integration test sends text through CIE, obtains a typed interpretation, handles clarification/disambiguation, produces a declarative plan, and proves no OS action occurs until the NOVA authorization/execution pipeline is explicitly invoked.

## Phase 0 audit and integration evidence (2026-12-20)
- Baseline audit `plans/F03_cie_baseline_audit.md` documented the compiled API, session isolation, JSON configuration loading, learning states, pattern/entity handling, doc-drift register D1-D6 and the original 14 test projects / 191 passing tests on `net8.0`.
- ADR-0001 sets NOVA-owned projects to `net10.0`/C#14 while CIE remains unmodified on `net8.0`; CIE pointers/global.json were not changed, and the CIE suite still passes 191/191.
- `src/NOVA.Contracts/Language/` holds the language contracts (`ILanguageService`, `ILanguageSession`, `InterpretationEnvelope`, configuration types) with no reference to CIE; `src/NOVA.Language/` holds `CieLanguageService` and `InterpretationMapper` (`tests/NOVA.Language.Tests/` 57 passed / 0 failed).
- Phase 0 Spike C (`spikes/NOVA.Spike.CieHarness/`) referenced the actual CIE assemblies through the NOVA adapter on `net10.0` and reported: 2 isolated sessions with distinct IDs; `open notepad` -> `ReadyForPlanning` with intent `application.open`, capability `application.launch` and `planIsDeclarativeOnly = true`; `open an application` -> `NeedsClarification` / `AskForSlot` with slot `application` and prompt `Which application should I open?`; follow-up `notepad` resolved in that session only; cross-session follow-up rejected; no new OS process spawned and no execution-named member or process/automation reference found in the language layer.
- **Done (2026-12-21)**: presentation and hardening completed. `NOVA.Core.Language.LanguageInterpretationService` wraps the adapter with serialized requests, a bounded timeout, cancellation, session recycling/recovery and privacy-minimized `language.interpret`/`language.session.reset` activity metadata (no raw input, slot values or exception messages). `NOVA.App` composes `CieLanguageService.CreateDefault()` and maps the Assistant route to `AssistantPage`, which displays outcome, move, intent, confidence, prompt/options, slots, session/correlation ids and any declarative proposal clearly labeled `NOT executed`; Reset session clears the active conversation. `NOVA.Language.Tests` now has 61 tests including 4 configured-intent end-to-end disambiguation tests (tie -> `NeedsDisambiguation`, in-session follow-up resolution, session isolation, negation rejection); `NOVA.Core.Tests` adds 9 coordinator tests (audit privacy, timeout/cancellation/failure recovery, concurrency, over-length input, end-to-end disambiguation) and 1 core boundary test. UI Automation (`winapp ui` 0.8.0) verified `open notepad` -> `ReadyForPlanning`, `open an application` -> clarification, in-session `notepad` follow-up and reset. CLI exposure is deferred to F22 (no CLI project exists; decision 8 open). Known limitations: live ambiguity requires configured intents because the built-in demo domain has none; Assistant page is an F03 preview, not full F02 conversation history; activity is local JSONL only.
- **F02 follow-up (2026-12-22)**: the Assistant route is now the full F02 conversation surface: `ConversationService` coordinates the same F03/F04 coordinator and renders distinct text replies and declarative NOT-executed action cards with bounded in-memory session history; CIE remains unmodified and unreachable outside `NOVA.Language`.
- **F17 vocabulary learning follow-up (2026-12-22)**: CIE's learning store states (`Suggested`, `Observed`, `Approved`, `Rejected`) and correction evidence are mapped through `IVocabularyLearningStore` to `NOVA.Core.Learning.VocabularyLearningService`, which persists review state in a versioned local SQLite database at `DataDirectory/learning/vocabulary.db`. CIE's `IntentEngine.Interpret` does not rank learned phrases, so `CieLanguageService` adds a narrow bridge: only when the engine returns `Unknown` with no question/negation/past/conditional signal and `UseApprovedLearning` is enabled, an explicitly approved phrase maps to a known intent and yields either a declarative plan through the normal planner (slot-free intents) or a text-only `Recognized` clarification prompt (required-slot intents). Existing interpretations are never overridden, and the adapter imports persisted snapshots through CIE's `JsonLearningRepository` while keeping raw CIE types out of NOVA contracts. CIE source remains unmodified.
