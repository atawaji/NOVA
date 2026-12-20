# Implementation Plan — F10: Application Launcher and Catalog

Priority: P1
Status: Not started
Specification: `docs/features/F10_application_launcher_and_catalog.md`

## Scope
Find and launch approved installed applications and user-approved shortcuts.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Index Start Menu/app registrations safely; resolve aliases; show match candidates; create launch capability with allow-listed targets and confirmation rules.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Resolution ambiguity, missing app, URI handling, path quoting, disabled target and launch verification tests.

## Acceptance gate
NOVA launches only resolved approved targets and reports the exact application selected.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
