# F28 — Settings and Configuration

## Requirement
Central validated settings for application, privacy, language, modules and policies.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Invalid configuration fails safely and never disables mandatory security controls.

## Implementation status (2026-12-21)
Done: versioned validated settings service with defaults, last-known-good recovery, atomic save, rollback preservation, serialized updates, reset, mandatory security policy constants and typed Settings UI. See the implementation plan for tests and deferred layers/import-export.

