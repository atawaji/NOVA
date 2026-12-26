# F09 — C# Windows Integration Layer

## Requirement
Typed C# adapters for Windows APIs and system operations that benefit from native interop.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Native operations route through registry/executor and expose consistent result contracts.

## Delivered (2026-12-24)
- **Contracts (`NOVA.Contracts.Windows`):** schema v1 bounds and limits, stable error codes (`invalid_request`, `not_supported`, `unsupported_platform`, `unsupported_os_version`, `unsupported_architecture`, `api_unavailable`, `permission_denied`, `cancelled`, `timed_out`, `not_found`, `path_not_allowed`, `launch_failed`, `notification_failed`, `shell_failed`, `os_error`, `outcome_unknown`, `output_invalid`), `WindowsAdapterStatus`/`WindowsAdapterOutcome` with bounded sanitized messages, typed request/result DTOs, versioned `OperatingSystemCapabilityReport` and the adapter interfaces. Raw command lines/arguments are not representable.
- **Adapters (`NOVA.Windows`):** read-only system info, application lifecycle (existing absolute `.exe` only, no arguments, no shell execution), bounded shell integration (known folders and existing directories contained in known folders), local notification (escaped toast XML, typed unsupported outcomes, redacted errors) and OS capability detection (platform/build 17763+/x64/notification API). The safe application catalog resolves only allowlisted aliases to installed executables under system/Windows directories.
- **Registry/executor binding:** `SystemInfoCapability` (`system.info.read`) and `ApplicationLaunchCapability` (`application.launch`) translate adapter outcomes consistently, validate output shape/resolved application identity and honor executor cancellation/timeout semantics. `AppServices` registers those two implementations (and, since 2026-12-26, the lazily composed `host.probe.echo` PowerShell probe bridge); authorization and confirmation run before implementation lookup, and all other built-ins fail closed at `implementation_unavailable`.
- **Tests and evidence:** 76 tests in `tests/NOVA.Windows.Tests` cover contracts, detection, adapters (fakes/injected side-effect boundaries), catalog, bridges, registry/executor integration, permission denial/confirmation/cancellation and architecture boundaries. F09 completion full local verification PASS on Windows x64 build `10.0.26300` only: NOVA **393 passed**, CIE 191 unmodified, MSIX publish OK, pack 96/96, Pester 26/0, PSScriptAnalyzer 0 findings. The 2026-12-26 Phase 4 completion slice passed full local verification with **417 NOVA tests** (including 22 probe bridge/pipeline/boundary tests and a live packaged PowerShell probe end-to-end), CIE 191, Pester 26/0, PSScriptAnalyzer 0 findings across 12 files, pack 96/96. Disposable-VM, other OS builds/architectures and real (non-injected) side-effect presentation/launch validation remain limitations; see `PROGRESS.md` and the F09 plan for exact evidence.
