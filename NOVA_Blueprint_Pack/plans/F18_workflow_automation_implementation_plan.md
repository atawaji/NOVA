# Implementation Plan — F18: Workflow Automation

Priority: P2
Status: Not started
Specification: `docs/features/F18_workflow_automation.md`

## Scope
Create and run reusable workflows from registered capability steps.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Define workflow schema, builder, validation, dry-run, execution history, failure branches and recovery points.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Graph validation, cycles, permission recheck, partial failure, cancellation and replay tests.

## Acceptance gate
Workflow cannot bypass capability authorization or hide side effects.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
