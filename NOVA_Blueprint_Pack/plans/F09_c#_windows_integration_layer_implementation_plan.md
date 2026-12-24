# Implementation Plan — F09: C# Windows Integration Layer

Priority: P0
Status: Done (2026-12-24) - typed Windows integration contracts, adapters, OS capability detection and two registry/executor capability bindings delivered with tests/evidence; Phase 4 exit gate remains NOT MET pending end-to-end PowerShell host binding and cross-cutting review.
Specification: `docs/features/F09_c#_windows_integration_layer.md`

## Scope
Typed C# adapters for Windows APIs and system operations that benefit from native interop.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Define adapter interfaces; implement app lifecycle, shell integration, system info and notification adapters; add OS capability detection.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Windows integration tests in disposable VM, unsupported API, permission denied and cancellation tests.

## Acceptance gate
Native operations route through registry/executor and expose consistent result contracts.

## Exit evidence
- **Contracts:** `src/NOVA.Contracts/Windows/WindowsIntegrationContracts.cs` adds schema v1 bounds, stable `WindowsAdapterErrorCodes`, feature identifiers, `WindowsAdapterStatus`/`WindowsAdapterOutcome` (bounded, control-character-sanitized safe messages), typed request/result DTOs for system info, application launch, known-folder/open-folder shell integration and notifications, a versioned OS capability report, and adapter ports (`ISystemInfoAdapter`, `IApplicationLifecycleAdapter`, `IShellIntegrationAdapter`, `INotificationAdapter`, `IOperatingSystemCapabilityDetector`). No raw command-line, argument or script text is representable.
- **Adapters and detection:** `src/NOVA.Windows/` (`net10.0-windows10.0.19041.0`, `TargetPlatformMinVersion 10.0.17763.0`, references only `NOVA.Contracts`) implements read-only `WindowsSystemInfoAdapter`, `WindowsApplicationLifecycleAdapter` (existing absolute `.exe` only, no arguments, `UseShellExecute=false`), `WindowsShellIntegrationAdapter` (known user folders only; open only existing directories contained inside resolved known folders), `WindowsNotificationAdapter` (WinRT toast XML built with escaped text nodes; missing API/unsupported OS returned as typed unsupported outcomes; exceptions redacted) and `OperatingSystemCapabilityDetector` (Windows/build 17763+/x64/notification API checks with `unsupported_platform`, `unsupported_os_version`, `unsupported_architecture`, `api_unavailable`).
- **Safe resolution and bridges:** `WindowsApplicationCatalog` resolves only allowlisted aliases (`notepad`, `calculator`/`calc`, `paint`/`mspaint`, `explorer`/`file explorer`) to existing executables under system/Windows directories. `SystemInfoCapability` (`system.info.read` v1.0.0) and `ApplicationLaunchCapability` (`application.launch` v1.0.0) bridge adapters to `ICapabilityImplementation`, map adapter statuses/error codes consistently (including `OutcomeUnknown` for uncertain non-idempotent launch outcomes and cancellation when the executor token is cancelled), validate output shape and require the launch result application id to match the resolved id.
- **Composition:** `NOVA.App` references `NOVA.Windows`; `AppServices` exposes the detector, adapters and catalog and registers only `system.info.read` and `application.launch` in the production `CapabilityImplementationRegistry`. Authorization/confirmation remain deny-by-default and precede implementation lookup; all other built-in capabilities remain unbound and fail closed at `implementation_unavailable`.
- **Tests:** `tests/NOVA.Windows.Tests` adds 76 xUnit tests across contracts, OS detection, system info, application lifecycle, application catalog, shell integration, notifications, bridge mapping/cancellation, registry/executor integration (permission denial, confirmation, cancellation, unbound fail-closed, privacy) and architecture boundaries guarding library references, raw command-line properties and page isolation. All side-effect tests use fakes/injected launchers/presenters, temporary directories and in-memory activity; no real application launch, notification, shell open, shutdown or deletion is executed.
- **Verification:** Windows x64 build `10.0.26300` host only. Full local `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` **PASS** (`C:\Temp\opencode\f09-verify.log`): pack 96/96; Debug/Release builds 0 errors/0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **393 passed, 0 failed** (317 prior + 76 Windows); CIE **191 passed** unmodified; Spikes A-E PASS; unsigned development MSIX publish; Pester **26/0**; PSScriptAnalyzer 0 findings across 12 files. Route smoke (`eng/smoke-phase1.ps1`, `C:\Temp\opencode\f09-smoke.log`) **12/12** routes exited 0 with `window-loaded` and 12 `shell.start` records.
- **Known limitations:** Windows integration tests were not executed on a disposable VM or additional OS builds/architectures; only the local Windows x64 build `10.0.26300` was available. WinRT toast presentation/unpackaged behavior is implemented against Windows SDK projections but not presented for real in tests (presenter is injected; failures map to typed errors). Shell integration and notifications are adapter-only and not yet bound as production capabilities; no PowerShell host capability bridge is bound yet (F08/F09 integration deferred); UI walkthrough is automated UI Automation rather than human Narrator/visual review; MSIX worker launch/signing/clean-VM validation remains F29. Do not mark complete without evidence.

Acceptance: **MET** - native adapter operations in production route through the capability registry, preflight/authorization/confirmation and executor, and expose consistent typed result contracts; all other capabilities remain fail-closed.
