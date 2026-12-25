# F01 — Desktop Shell and Navigation

## Requirement
WinUI 3 desktop control center with Dashboard, Assistant, Console, Automation, System, Files, Applications, Capabilities, Plugins, Activity, Settings and Help.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
App starts reliably; every route opens; no view directly invokes OS or PowerShell operations.

## Implementation status (2026-12-21)
Done: shell, route registry/navigation service, 12 routes, real Dashboard/Activity/Settings pages, accessible placeholder pages, automated route/architecture checks and UI Automation-driven accessibility walkthrough (keyboard traversal/activation, accessible names, resize/compact pane, reduced-motion toggle) are complete. See the implementation plan for evidence.

Additive note (2026-12-25): an experimental thirteenth `experimental` route previews whole-application visual styles (`appearance.interfaceStyle`) as a purely visual layer; the 12 phase-gate routes and navigation behavior are unchanged. See `docs/UX_AND_VISUAL_SYSTEM.md` and the root `PROGRESS.md` evidence log.

