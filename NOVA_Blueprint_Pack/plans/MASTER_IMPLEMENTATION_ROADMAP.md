# Master Implementation Roadmap

## Guiding sequence
Build vertical slices that establish the shared safety and hybrid architecture early. Do not implement dozens of disconnected features before the capability contract and execution gate exist.

### Phase 0 — Repository and technical validation
- Inventory current repository, `Bot.bat`, `Bot2.bat`, and CIE archive.
- Confirm .NET/WinUI/PowerShell versions and packaging compatibility on target Windows machines.
- Prototype PowerShell SDK/runspaces versus isolated worker; decide with measurements.
- Create solution, architecture tests, CI, documentation and baseline test report.
**Gate:** clean build, reproducible environment, hybrid boundary proven, no unresolved critical security design.

### Phase 1 — Application foundation (F01, F26, F28)
- Shell, navigation, logging/activity foundation, settings and DI composition.
**Gate:** desktop shell starts, routes work, logs are privacy-safe, settings migrate safely.

### Phase 2 — Language and conversation (F02, F03, F04, F17)
- Integrate CIE; conversation sessions; clarification; approved vocabulary learning.
**Gate:** deterministic interpretation and isolated sessions; no execution path from NLP alone.

### Phase 3 — Capability and security core (F05, F06, F07)
- Registry, plan validation, authorization, confirmations, typed execution results.
**Gate:** end-to-end test proves deny-by-default and exact-plan confirmation.

### Phase 4 — Hybrid execution and Windows foundation (F08, F09)
- PowerShell host, module contract, C# adapters, structured results and cancellation.
**Gate:** approved PowerShell function runs; arbitrary command input is rejected; crash/timeout tests pass.

### Phase 5 — First useful capabilities (F10, F11, F12, F13, F14)
- App launch, scoped file operations, read-only system status, process inspection, calculator.
**Gate:** user-visible value with permission and audit controls.

### Phase 6 — Personalization and UX depth (F15, F16, F24, F25, F30)
- Preferences, user-approved memory, personality, accessibility and onboarding.
**Gate:** user can inspect/edit/clear stored data and operate all core flows accessibly.

### Phase 7 — Automation (F18, F19, F21, F22)
- Workflows, scheduler, notifications and CLI.
**Gate:** workflow permissions are rechecked at each run; schedules visible and cancellable.

### Phase 8 — Voice and portability (F20, F27, F29)
- Voice, backup/restore and packaging/update.
**Gate:** consent/privacy validated; install/update/recovery tested in clean VM.

### Phase 9 — Extensions (F23)
- Plugin trust, isolation and lifecycle.
**Gate:** threat model and isolation assessment approved before third-party code is enabled.

## Cross-cutting gates
Every phase includes unit/integration tests, threat review, accessibility impact, migration review, documentation update and performance measurement. Dependencies may shift based on technical validation; update this roadmap with an ADR rather than silently skipping gates.
