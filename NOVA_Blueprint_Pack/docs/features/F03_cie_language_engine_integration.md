# F03 — CIE Language Engine Integration

## Requirement
Adapter around existing deterministic Custom Intent Engine; preserve its API and session isolation.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
NOVA receives structured interpretations while CIE remains unable to execute OS actions.

## Implementation status (2026-12-21) - Done
- Contracts: `src/NOVA.Contracts/Language/` (`ILanguageService`, `ILanguageSession`, `InterpretationEnvelope`, `LanguageInteractionResult`); no engine or process reference.
- Adapter: `src/NOVA.Language/` (`CieLanguageService`, `InterpretationMapper`) maps all six outcomes, owns isolated sessions, loads declarative intent configuration atomically and produces plans only for `ReadyForPlanning`.
- Application coordination: `src/NOVA.Core/Language/LanguageInterpretationService` serializes requests, enforces timeout/cancellation, recycles sessions after failure/timeout/cancellation and writes privacy-minimized activity metadata without raw input.
- Presentation: `src/NOVA.App/Pages/AssistantPage` (Assistant route) shows structured outcome, prompts/options, slots and declarative proposals explicitly labeled not executed; Reset session clears the active conversation. CLI exposure is deferred to F22 because no CLI exists yet (decision 8 open).
- Tests: 61 language tests (including configured-intent end-to-end disambiguation, isolation and architecture boundaries) + 9 coordinator tests + 1 core boundary test. UI Automation verified ready/clarification/follow-up/reset flows on the validated host. CIE remains unmodified (191 tests pass).
