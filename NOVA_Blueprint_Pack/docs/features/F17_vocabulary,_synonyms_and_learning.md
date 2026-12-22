# F17 — Vocabulary, Synonyms and Learning

## Requirement
Extend CIE vocabulary through explicit corrections and approval workflow.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Unapproved phrases cannot affect recognition; learning never writes executable code.

## Implementation status (2026-12-22) - Done
- Contracts: `NOVA.Contracts.Learning` adds typed review states (`Suggested`, `Observed`, `Approved`, `Rejected`), normalized `VocabularyEntry`, correction evidence, a schema-versioned `VocabularySnapshot` v1, load/mutation outcomes, `IVocabularyLearningService` and a narrow `IVocabularyLearningStore` adapter port. Contracts expose no execution-named members or OS/process references.
- Persistence: `NOVA.Core.Learning.VocabularyDatabase` uses `Microsoft.Data.Sqlite 10.0.16` (SQLite 3.54.0) for a versioned local database at `DataDirectory/learning/vocabulary.db`, with WAL journal mode, parameterized SQL, CHECK constraints, `PRAGMA user_version = 1`, transactional phrase + correction saves and fail-closed rejection of corrupt or newer-schema databases. It stores phrase mappings and correction evidence only; no scripts, commands or executable code are written.
- Service: `VocabularyLearningService` normalizes safely (trim/collapse whitespace, lowercase, maximum 200 characters), validates declared intent ids, deduplicates phrase variants, records explicit corrections as suggestions, promotes repeated observations to `Observed` without auto-approval, requires explicit approval before recognition may use a phrase, keeps rejected phrases inert until explicitly re-approved, demotes a changed approved mapping to `Suggested` (or removes it via forget), serializes mutations/concurrent corrections and persists review state across restarts. Activity category `learning` records privacy-minimized metadata only (no raw phrase text); activity failures never break learning.
- Recognition bridge: `CieLanguageService` maps the unmodified CIE engine's learning states/snapshot through the adapter port and only consults approved phrases when the engine returns `Unknown` for a non-question, non-negated, non-past, non-conditional utterance and `UseApprovedLearning` is enabled. An approved phrase maps to a known intent; intents without required slots build a declarative plan through the normal planner, while intents with required slots return text-only `Recognized` with a clarification prompt. Existing interpretations are never overridden, and learned input remains an exact intent hint that never injects raw phrase text into plans or executes anything.
- Presentation: `AssistantPage` adds a "Vocabulary learning" card with live status counts, a target-intent selector, phrase input, `Record suggestion`/`Learn last correction` actions and review queue rows with accessible Approve/Reject/Forget controls and explicit state/effect text. Load failures show a warning InfoBar and leave no learned phrases active; invalid input, cancellation and persistence failures are reported safely.
- Tests/evidence: `tests/NOVA.Language.Tests/LearningVocabularyTests.cs` (13 cases) covers unapproved isolation, approval/recognition, required-slot text-only behavior, non-override of existing interpretation, negation/question/past/conditional guards, rejection/forgetting, repeated observations, mapping replacement, injection-like phrase content as literal data and snapshot import; `tests/NOVA.Core.Tests/VocabularyLearningServiceTests.cs` (15 tests) covers state transitions, deduplication, poisoning/regression behavior, SQLite persistence across restart, corrupt/unsupported-schema fail-closed recovery, persistence failure fallback, invalid inputs, cancellation, concurrency, activity privacy/failure isolation, no executable files and disposal; architecture boundary tests guard contracts and layers. UI Automation verified record suggestion, unapproved no-effect, approval + recognition as NOT-executed declarative plan, reject/forget rollback, explicit-correction learning, invalid input, restart persistence, and corrupt-database safe failure.
