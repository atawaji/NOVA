# Implementation Plan — F01: Desktop Shell and Navigation

Priority: P0
Status: Done (2026-12-21)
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

## Implementation status (2026-12-21)
Delivered:
- `src/NOVA.Contracts/Navigation/NavigationContracts.cs`: stable IDs for all 12 routes, route metadata, navigation result and change event contracts.
- `src/NOVA.Core/Navigation/`: `RouteRegistry` with grouped routes and glyphs, `INavigationService`, and `NavigationService` with validation, bounded history/back and change notifications.
- `src/NOVA.App/`: `Pages/ShellPage` (`NavigationView` built from the registry, back navigation, content frame, route title, error InfoBar and theme application), `Pages/DashboardPage`, `Pages/ActivityPage`, `Pages/SettingsPage`, `Pages/PlaceholderPage`, `Services/RoutePageMap` and `Services/AppServices` composition root. The old scaffold `MainPage` was removed.
- Local launch hooks `NOVA_APP_MARKER`, `NOVA_APP_AUTOCLOSE_MS` and optional isolated `NOVA_DATA_DIR`; `eng/smoke-phase1.ps1` opens every route with an isolated data directory.

Evidence:
- `dotnet build NOVA.sln` Debug/Release: 0 errors, 0 NOVA warnings (5 pre-existing CIE warnings).
- `NOVA.Core.Tests.NavigationServiceTests`: 6 tests covering all 12 routes, unknown/empty rejection, duplicate suppression, bounded history and back navigation.
- `eng/smoke-phase1.ps1`: 12/12 routes exited 0, wrote `window-loaded`, and produced 12 `shell.start` activity records.
- `ArchitectureBoundaryTests`: Core/Contracts and App/Pages contain no process/PowerShell invocation tokens; App pages call `AppServices` only.
- Local Release executable and `dotnet run` launch both wrote `window-loaded` and exited 0.
- Accessibility walkthrough (2026-12-21, validated Windows x64 host, `winapp ui` 0.8.0 UI Automation): keyboard Tab order reached pane toggle, navigation items and page actions; Down/Enter activation opened all 12 routes; Back returned to the previous route; navigation items, buttons, Settings controls, Activity cards and the export-preview dialog exposed accessible names; resizing to 900x600 and 520x500 collapsed the pane to compact mode with a keyboard-operable Open/Close Navigation toggle and scrollable content; reduced-motion checkbox toggled by keyboard and persisted to settings JSON; no custom decorative animation exists in the app.

Completed:
- [x] Keyboard-only traversal, screen-reader label/focus review, resize/layout check and reduced-motion check on the validated host (UI Automation-driven walkthrough; a human Narrator session is still recommended when future visual changes land).

