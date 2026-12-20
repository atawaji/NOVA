# Implementation Plan — F22: Console and CLI

Priority: P2
Status: Not started
Specification: `docs/features/F22_console_and_cli.md`

## Scope
Secondary command interface for diagnostics and explicit capability invocation.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Build command parser with structured verbs/args; provide help, status, capability listing and safe invocation; do not embed unrestricted shell.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Parser injection, unknown command, permission checks, cancellation and parity tests.

## Acceptance gate
CLI uses the same contracts and policy gates as GUI.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
