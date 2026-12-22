# Implementation Plan — F17: Vocabulary, Synonyms and Learning

Priority: P1
Status: **Done** (2026-12-22) - review-gated vocabulary learning, SQLite persistence, approved-phrase recognition bridge, Assistant review queue and tests implemented and verified. See completion evidence below.
Specification: `docs/features/F17_vocabulary,_synonyms_and_learning.md`

## Scope
Extend CIE vocabulary through explicit corrections and approval workflow.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Use CIE learning states; capture unknown phrase suggestions; normalize safely; add review queue and versioned JSON/DB persistence.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Suggested/Observed/Approved/Rejected transitions, poisoning attempts, duplicate synonyms and regression corpus.

## Acceptance gate
Unapproved phrases cannot affect recognition; learning never writes executable code.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Discovery and completion evidence (2026-12-22)

Discovery found CIE already exposes a learning store with `Suggested`/`Observed`/`Approved`/`Rejected` states, correction evidence and JSON snapshot import, but `IntentEngine.Interpret` only surfaces learned data in its explanation and does not let learned phrases affect ranking; NOVA also lacked a durable learning database, review workflow and UI. No CIE source changes were needed. Deviation from the original "JSON/DB" wording: NOVA persists vocabulary in a versioned SQLite database (the baseline persistence choice from ADR-0004) rather than a bespoke JSON file; the adapter still uses CIE's JSON snapshot format internally for `ImportSnapshot`.

Delivered:
- `NOVA.Contracts.Learning`: review-state enum, normalized entry and correction DTOs, versioned snapshot schema v1, load/mutation result/status types, `IVocabularyLearningService` and `IVocabularyLearningStore`; no execution authority or execution-named members.
- `NOVA.Core.Learning.VocabularyDatabase`: SQLite learning database at `DataDirectory/learning/vocabulary.db` with WAL mode, parameterized SQL, CHECK constraints, `PRAGMA user_version = 1`, transactional phrase + correction save and fail-closed handling of corrupt/unsupported schema versions.
- `NOVA.Core.Learning.VocabularyLearningService`: safe normalization/validation, deduplication, correction-to-suggestion capture, `Suggested -> Observed` via repeated observations without auto-approval, explicit approve/reject/forget transitions, changed-mapping demotion/re-approval, serialized mutations, privacy-minimized `learning` activity with no raw phrase text, persistence-error fallback to in-memory state with warning, cancellation and disposal safety. Learning never writes executable code or files other than `vocabulary.db` (plus SQLite WAL/SHM sidecars).
- `NOVA.Language.CieLanguageService` + `InterpretationMapper`: adapter learning mapping and approved-phrase recognition bridge. Approved vocabulary is consulted only for `Unknown` non-question/negated/past/conditional utterances when `UseApprovedLearning` is on; slot-free intents build a declarative plan through the normal planner, required-slot intents return text-only `Recognized` with a clarification prompt, and existing interpretations are never overridden. Phrase content stays literal data and is never embedded in plans.
- `NOVA.App`: `AppServices` composes the shared adapter and learning service and loads `vocabulary.db` at startup; `AssistantPage` adds the "Vocabulary learning" card with live status, target-intent selector, phrase input, `Record suggestion`, `Learn last correction`, review queue rows with accessible Approve/Reject/Forget controls, explicit state/effect copy, and safe load/save/invalid-input feedback.
- Tests: `LearningVocabularyTests` (13 cases) and `VocabularyLearningServiceTests` (15 tests), plus architecture guards; total NOVA tests **195 passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 83, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18).

Verification (validated Windows x64 build `10.0.26300`, target PowerShell 7.6.11):
- `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` -> **PASS** (`C:\Temp\opencode\f17-verify.log`): pack 96/96; Debug/Release builds 0 errors and 0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **195 passed, 0 failed**; CIE **191 passed** unmodified; Spikes A-E PASS; unsigned development MSIX publish; Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
- `eng/smoke-phase1.ps1` -> 12/12 routes exited 0 with `window-loaded` markers and 12 `shell.start` records (`C:\Temp\opencode\f17-smoke.log`).
- `winapp ui` 0.8.0 UI Automation walkthrough on isolated data (`C:\Temp\opencode\f17-uia\`): recording `print my grocery list` as `Suggested` left the phrase `Unknown` with no proposal; approving it produced `ReadyForPlanning` and a proposal card labeled NOT executed; `warp drive offline -> system.shutdown` could be approved (plan NOT executed), rejected (returned to `Unknown`) and forgotten; empty phrase/input showed safe inline errors; `Learn last correction` recorded the explicit correction as a suggestion; a second unique phrase remained `Unknown` while suggested and became recognized only after approval; the app restarted with the same database and kept approved phrases (`Vocabulary status: 2 approved, 2 awaiting review, 0 rejected`) and recognition; a separate data directory with a corrupt `vocabulary.db` loaded with `Learning database unavailable` / "No learned phrases are active" and recorded `learning.store.loadFailed` (`storageError`, `InvalidDataException`) while the shell stayed usable.

Acceptance status: **MET (2026-12-22)**. Unapproved, observed, rejected and forgotten phrases cannot affect recognition; only explicitly approved phrases may influence recognition as declarative intent hints, and learning never writes executable code. Limitations: vocabulary is exact-phrase only (no fuzzy/stemmed synonym expansion), persisted phrases/corrections are stored in plaintext local SQLite without encryption at rest, there is no CLI vocabulary surface yet (F22, decision 8 open), and the UI walkthrough is automated UI Automation rather than a human Narrator/visual pass.
