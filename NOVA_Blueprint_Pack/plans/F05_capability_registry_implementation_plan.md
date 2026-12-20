# Implementation Plan — F05: Capability Registry

Priority: P0
Status: Not started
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
