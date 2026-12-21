# F26 — Activity, Diagnostics and Audit

## Requirement
User-visible history and privacy-aware technical diagnostics.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Every action has an auditable status without logging secrets or excessive content.

## Implementation status (2026-12-21)
Done: redacted JSON Lines activity service with retention, concurrent-write serialization, corrupt-line recovery, export preview/export and Activity UI; shell start, navigation, settings save/reset and export are audited. See the implementation plan for tests and limitations.

