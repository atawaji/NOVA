# Implementation Plan — F28: Settings and Configuration

Priority: P0
Status: Done (2026-12-21)
Specification: `docs/features/F28_settings_and_configuration.md`

## Scope
Central validated settings for application, privacy, language, modules and policies.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Implement typed options, layered config, migration, settings UI, validation feedback and last-known-good recovery.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Invalid config, future schema, concurrent update, permission settings and rollback tests.

## Acceptance gate
Invalid configuration fails safely and never disables mandatory security controls.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

## Implementation status (2026-12-21)
Delivered:
- `src/NOVA.Contracts/Settings/SettingsContracts.cs`: schema v1 settings records for application/start route, appearance/theme/reduced motion, language/verbosity, privacy/retention, diagnostics and disabled modules; validation/load/save results; `MandatorySecurityPolicy` constants for confirmation required, no elevation and no raw shell execution.
- `src/NOVA.Core/Settings/`: `SettingsValidator` and `SettingsService` (built-in defaults, JSON user layer, schema/future rejection, corrupt/future primary fallback to last-known-good, atomic save with valid-backup promotion, validation failures preserve active settings, serialized `UpdateAsync`, reset).
- `src/NOVA.App/`: `SettingsPage` with typed controls, validation error feedback, save/reset confirmation, mandatory security-control note and theme application through the shell.

Evidence:
- `NOVA.Core.Tests.SettingsServiceTests`: 16 test cases covering defaults, round-trip, privacy ranges, invalid start route/theme/language/modules, future schema fallback, corrupt primary fallback, rollback preservation, 20 concurrent updates with no lost changes, reset, mandatory security constants not persisted, unknown JSON properties ignored and camelCase versioned output.
- `ArchitectureBoundaryTests`: Core/Contracts contain no process/PowerShell invocation tokens and Core references no PowerShell/Windows App SDK packages.

Limitations: schema v1 is the baseline (no older migration exists yet); machine/feature/session override layers and settings import/export remain for future features and F27. Settings for features not yet implemented (voice, memory, notifications, PowerShell policy) will be added with those features.

