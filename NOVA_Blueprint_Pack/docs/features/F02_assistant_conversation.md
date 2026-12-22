# F02 — Assistant Conversation

## Requirement
Text-first conversation surface with session history, input composer, streaming/progress status, cancellation and structured action cards.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Conversation works offline and clearly distinguishes text replies from proposed operations.

## Implementation status (2026-12-22) - Done
- Contracts: `NOVA.Contracts.Conversation` adds typed conversation entry kinds (`UserMessage`, `AssistantReply`, `ProposedOperation`, `Notice`), structured display-only `ConversationActionCard`/`ConversationActionStep` records, immutable `ConversationSnapshot`, `ConversationProgress` stages, and turn/control result wrappers. No contract exposes an execution-named member or OS/engine reference.
- Application coordination: `NOVA.Core.Conversation.ConversationService` coordinates all turns through F03/F04 `LanguageInterpretationService` (never CIE directly), serializes turns, reports preparing/interpreting/completed progress, composes distinct plain-text replies and declarative proposed-operation cards, and maintains a bounded (default 200 entries), monotonic, session-scoped in-memory history. History clears on reset, expiry, session recycle, timeout, cancellation and adapter failure; it is never written to durable storage (F16 owns user-approved durable memory). Explicit abandon appends a neutral notice while keeping the session usable; explicit correction marks the user entry and discards pending context.
- Presentation: `AssistantPage` is now a text-first conversation surface with a multiline composer, Send/Correct request/Abandon clarification/Reset session/Cancel controls, progress status, notice/error/success InfoBar feedback, bounded scrollable history, role-labeled user and assistant entries, and distinct structured action-card cards explicitly marked `NOT executed` with untrusted language-configuration claims labeled as such. Accessible names and polite live-region status are provided for history, composer, progress and session state.
- Tests/evidence: 15 conversation service tests cover offline ready turns with distinct text reply/action card and progress, clarification/follow-up, empty/whitespace/multiline/injection-like input, over-length rejection, mid-flight and pre-cancelled turns, adapter failure/timeout recovery, bounded monotonic in-memory history with no durable files, idle expiry with clean new session notice, abandon/reset, explicit correction, non-ready text-only outcomes, concurrent serialization, privacy-safe activity and service lifecycle/boundaries; architecture tests assert conversation contracts expose no execution members. UI Automation verified empty-input validation, clarification, abandon, explicit correction with proposal card labeled NOT executed, reset, and history retention across page navigation. Conversation works fully offline through the deterministic CIE adapter.
- Limitations: progress is staged (`Preparing`, `Interpreting`, `Completed`) with an indeterminate bar rather than token-level streaming; history is in-memory and session-scoped only (durable memory is F16); no CLI surface yet (F22, decision 8 open); activity remains local JSONL only.
