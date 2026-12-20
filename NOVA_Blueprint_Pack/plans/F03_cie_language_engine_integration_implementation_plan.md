# Implementation Plan — F03: CIE Language Engine Integration

Priority: P0
Status: Discovery complete — baseline audit in `plans/F03_cie_baseline_audit.md`; contracts, adapter and tests not started
Specification: `docs/features/F03_cie_language_engine_integration.md`

## Scope
Adapter around existing deterministic Custom Intent Engine; preserve its API and session isolation.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Audit archive/source; pin project/API version; create adapter and mapping for six interpretation outcomes; add intent/config bootstrap; maintain compatibility tests.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Adapter contract tests, regression corpus, multi-session concurrency, malformed config and no-side-effect tests.

## Acceptance gate
NOVA receives structured interpretations while CIE remains unable to execute OS actions.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

Discovery exit evidence (2026-12-20): `plans/F03_cie_baseline_audit.md` — CIE builds (net8.0) and 191 tests pass on the development machine; six outcomes, session isolation, config and learning states verified in source; doc-drift register D1–D6; no adapter exists yet, so the acceptance gate is not met.
