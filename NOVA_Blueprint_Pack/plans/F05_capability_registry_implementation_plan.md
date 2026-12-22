# Implementation Plan — F05: Capability Registry

Priority: P0
Status: **Done** (2026-12-22) - typed capability contracts, built-in metadata registry, strict declarative manifest loader, read-only Capabilities browser/diagnostics and tests implemented and verified. See completion evidence below.
Specification: `docs/features/F05_capability_registry.md`

## Scope
Discover and register typed operations with version, implementation, schema, risk and permission metadata.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Define contracts; implement built-in registry; load declarative manifests; validate duplicates/dependencies; expose capability browser and diagnostics.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Schema validation, duplicate IDs, unknown version, disabled capability and malicious manifest tests.

## Acceptance gate
Only registered, enabled, compatible capabilities can be resolved.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Discovery and completion evidence (2026-12-22)

Discovery found no production capability registry existed: the only metadata contract was the Phase 0 Spike D prototype (`spikes/NOVA.Spike.CapabilityBoundary/`), which is validation code and not imported. CIE's demo domain uses capability IDs such as `system.info.read`, `application.launch`, `system.shutdown`, `file.search`, `file.delete`, `system.volume` and `communication.email.send`; the built-in catalog mirrors those IDs as declarative metadata only. No Windows capability adapter, PowerShell host, execution pipeline or authorization/confirmation token exists yet, so F05 deliberately stops at metadata and resolution; implementation references are stable logical identifiers with no code binding, and no new dependency was added.

Delivered:
- `NOVA.Contracts.Capabilities.CapabilityContracts`: `CapabilityContract` limits/versions, risk (`ReadOnly`, `LowImpactWrite`, `Moderate`, `HighImpact`, `Restricted`), implementation kind (`CSharp`, `PowerShell`, `Plugin`), parameter type (`String`, `Boolean`, `Integer`), platform/architecture enums, `CapabilityRuntimeEnvironment`, `CapabilityCompatibilityRequirement`, typed input/output descriptors, `CapabilityDescriptor`, `CapabilityRegistration`, resolution status/result (`Resolved`, `NotFound`, `Disabled`, `VersionMismatch`, `Incompatible`), manifest issue/load/snapshot records and `ICapabilityRegistry`. No execution-named members or OS/process references.
- `NOVA.Core.Capabilities.BuiltInCapabilityCatalog`: seven enabled built-in metadata entries with display names, descriptions, categories, typed inputs/outputs, permissions, risk/confirmation policy, idempotency, cancellation, timeout, logical implementation reference, compatibility and verification strategy.
- `NOVA.Core.Capabilities.CapabilityRegistry`: validates built-ins at construction, exposes immutable snapshots, supports optional injected environment/clock/activity service, resolves only registered + enabled + compatible entries whose dependencies also resolve, rejects version mismatches with `VersionMismatch`, serializes reloads, swaps snapshots atomically and preserves the previous snapshot on cancellation; records privacy-minimized `capabilities.registry.loaded` and `capabilities.manifest.rejected` activity with failures swallowed.
- `NOVA.Core.Capabilities.CapabilityManifestLoader` + `CapabilityValidator`: top-level `*.json` manifests in `DataDirectory/capabilities` using schema `"1"`; strict JSON (unknown fields, comments, trailing commas and numeric enum values rejected), strict UTF-8, 256 KiB per-file limit, at most 100 files/100 capabilities per manifest/500 total/30 inputs/30 outputs/20 permissions/20 dependencies, field length and pattern validation, reparse-point files rejected, risk requires confirmation unless read-only, `Restricted` must be disabled, identifiers and implementation references restricted to safe logical forms (no path traversal or commands), duplicate IDs rejected (within/across manifests and against built-ins; built-ins are never overridden), dependencies must exist and be acyclic; each manifest is accepted or rejected atomically and diagnostics never echo raw manifest content. No files are written by the registry.
- `NOVA.App`: `Services/AppServices` adds `Capabilities`, `CapabilitiesLoadResult` and `ReloadCapabilitiesAsync()`, loading `DataDirectory/capabilities` at startup with safe fallback; `Pages/CapabilitiesPage` replaces the placeholder on the `capabilities` route with a read-only browser (summary, filter, reload, InfoBar, diagnostics card, per-capability metadata cards, accessible names) and calls only application services.
- Tests: `NOVA.Core.Tests.CapabilityRegistryTests` (20 tests) covers normal resolution, unknown capability/version, disabled, compatibility (platform/min-version/architecture), dependencies and dependency cycles, unknown dependencies, duplicate IDs, schema/enum/unknown-field/malformed JSON, invalid/oversize UTF-8 and byte limits, path traversal IDs/references, risk confirmation/restricted rules, reload atomicity, invalid manifest directory, activity privacy/failure isolation, concurrent resolve/reload and cancellation; `ArchitectureBoundaryTests` adds a capability-contract no-execution-member guard.

Verification (validated Windows x64 build `10.0.26300`, target PowerShell 7.6.11):
- `eng/verify-phase0.ps1 -WorkerPwsh <pwsh 7.6.11>` -> **PASS** (`C:\Temp\opencode\f05-verify.log`): pack 96/96; Debug/Release builds 0 errors/0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **216 passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 104 = 6 navigation + 16 settings + 10 activity + 6 architecture + 16 language coordinator + 15 conversation + 15 vocabulary learning + 20 capability registry, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS; unsigned development MSIX publish; Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
- `eng/smoke-phase1.ps1` -> 12/12 routes exited 0 with `window-loaded` markers and 12 `shell.start` records (`C:\Temp\opencode\f05-smoke.log`).
- `winapp ui` 0.8.0 UI Automation on isolated data (`C:\Temp\opencode\f05-uia\`): Capabilities page listed 8 entries (7 built-in + 1 accepted manifest `demo.notes.list`), displayed 2 safe diagnostics for the rejected malicious manifest (`manifest` values not echoed), filtered to the demo capability and showed PowerShell implementation metadata explicitly marked metadata only, and `Reload manifests` reported the validation warning InfoBar. Activity log recorded `capabilities.registry.loaded` and `capabilities.manifest.rejected` with counts/safe codes and no raw manifest content.

Acceptance status: **MET (2026-12-22)**. Only registered, enabled, compatible capabilities with available dependencies resolve to metadata; disabled, missing, wrong-version, incompatible and dependency-unavailable entries never return a descriptor. Limitations: metadata/registry only (no execution pipeline or authorization/confirmation tokens yet - F06/F07); built-in implementation references are logical identifiers with no bound adapter; compatibility uses injected runtime platform/OS version/process architecture and a single declared version per capability (no ranges/multi-version catalog yet); manifests are validated locally but not signed (F23 plugin trust model remains open); `CapabilitiesPage` is a read-only browser with no CLI surface yet (F22, decision 8 open); UI verification is automated UI Automation rather than a human Narrator/visual pass.
