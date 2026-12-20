# Implementation Plan — F30: Help, Onboarding and Capability Discovery

Priority: P1
Status: Not started
Specification: `docs/features/F30_help,_onboarding_and_capability_discovery.md`

## Scope
Explain capabilities, examples, permissions and limitations to users.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Build first-run tour, searchable capability catalog, contextual help, command examples and permission explanations.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Help search, stale capability docs, keyboard access and unsafe example review.

## Acceptance gate
Users can discover supported actions and understand why a request is unavailable or needs confirmation.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
