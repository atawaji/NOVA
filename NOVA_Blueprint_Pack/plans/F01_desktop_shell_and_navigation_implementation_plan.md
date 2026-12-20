# Implementation Plan — F01: Desktop Shell and Navigation

Priority: P0
Status: Not started
Specification: `docs/features/F01_desktop_shell_and_navigation.md`

## Scope
WinUI 3 desktop control center with Dashboard, Assistant, Console, Automation, System, Files, Applications, Capabilities, Plugins, Activity, Settings and Help.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Build app lifecycle, shell window, navigation service, view model base, route registry, responsive sidebar and empty-state pages. Wire health/status indicators after core services exist.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Navigation tests, launch/close tests, keyboard traversal, resize/layout checks, reduced-motion and screen-reader checks.

## Acceptance gate
App starts reliably; every route opens; no view directly invokes OS or PowerShell operations.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
