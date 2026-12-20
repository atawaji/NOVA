# Implementation Plan — F07: Authorization and Confirmations

Priority: P0
Status: Not started
Specification: `docs/features/F07_authorization_and_confirmations.md`

## Scope
Enforce permissions and risk-based confirmation for every side-effecting operation.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Create policy engine, permission store, confirmation UI, plan-bound approval tokens and audit decision records. Deny by default for unknown permissions.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Allow/deny matrix, expired confirmation, changed plan hash, revoked permission, bulk-scope and privilege tests.

## Acceptance gate
A confirmation applies only to the exact reviewed operation and cannot be replayed for changed parameters.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
