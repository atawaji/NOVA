# F04 — Dialogue, Clarification and Context

## Requirement
Manage clarification, slot filling, ambiguity, session context and explicit user corrections.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Ambiguous or incomplete requests never execute; clarification resumes the correct session.

## Implementation status (2026-12-22) - Done
- Contracts: `NOVA.Contracts.Language` adds typed `LanguageSessionActionResult`/`LanguageSessionActionStatus` and extends `LanguageInteractionResult` with `SessionExpired` and `IsCorrection`; contracts expose no execution-named members.
- Application coordination: `NOVA.Core.Language.LanguageInterpretationService` owns the active session, adds idle context expiry (default 5 minutes via `TimeProvider`), explicit pending-clarification abandon that keeps the session usable, and explicit correction that discards pending/clarified context before fresh interpretation. Timeout/cancellation/failure still recycle the session; correction and expiry are audited without raw input.
- Presentation: `AssistantPage` presents clarification/disambiguation prompts, typed-slot validation feedback, expiry/reset/cancel states, accessible Correct request, Abandon clarification and Reset session controls, and continues to label declarative proposals NOT executed.
- Tests/evidence: dialogue flow coverage for missing/invalid slots, ambiguity, negation, question-vs-command, session isolation, abandon/topic change, context expiry, explicit correction and recovery; UI Automation verified clarify, abandon, fresh follow-up, invalid-slot re-ask, correction and reset. CIE remains unmodified.
