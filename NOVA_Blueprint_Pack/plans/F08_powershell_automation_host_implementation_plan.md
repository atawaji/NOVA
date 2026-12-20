# Implementation Plan — F08: PowerShell Automation Host

Priority: P0
Status: Not started - Phase 0 Spike A runtime proof and ADR-0002 are complete (`spikes/NOVA.Spike.PowerShell/`); the production host remains unimplemented.
Specification: `docs/features/F08_powershell_automation_host.md`

## Scope
First-class PowerShell execution runtime for approved module functions under NOVA policy.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Prototype SDK/runspaces and worker-process alternatives; benchmark; define protocol; implement module resolver, parameter binding, stream capture, cancellation, timeout and worker recycle.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Pester module tests, host protocol tests, injection tests, worker crash, malformed output, concurrency and timeout tests.

## Acceptance gate
Only named approved functions run; raw command strings are rejected; structured results validated.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Phase 0 Spike A evidence (2026-12-20)

- ADR: `docs/adr/ADR-0002-powershell-host-runtime.md` selects the out-of-process worker as the production default and targets PowerShell `7.6.11` / `Microsoft.PowerShell.SDK 7.6.11`. The in-process SDK is optional only for trusted host-internal low-latency cases and never for untrusted modules. PowerShell `7.7.1` passed the worker spike, but its SDK line targets `net11.0`; moving requires a new ADR.
- Prototype harness `spikes/NOVA.Spike.PowerShell/` ran on `net10.0` with portable `pwsh 7.6.11`: in-process cold median 27.643 ms, warm median 0.432 ms, p95 0.550 ms, working set 95.79 MB; worker cold median 1,264.69 ms, warm median 1.796 ms, p95 2.591 ms, working set 98.8 MB, private memory 39.81 MB.
- Functionally proven for both paths: typed input and structured output validation, unapproved function rejection, invalid typed input rejection, error isolation, cancellation (in-process 264.80 ms with a fresh runspace; worker 295.06 ms with process kill and recycle), timeout (host timeout 293.55 ms; in-process 276.36 ms), worker rejection of raw `rawCommand`, malformed JSON and module SHA-256 mismatch, and continued worker health after rejected requests.
- Protocol and security follow-ups are recorded in `docs/POWERShell_HOST_PROTOCOL.md`, `docs/SECURITY_MODEL.md` and ADR-0002. Tests: Pester `tests/PowerShell/NovaSpikeModule.Tests.ps1` 11 passed / 0 failed; PSScriptAnalyzer 0 findings across 7 NOVA-owned PowerShell files.
- These are spike libraries only. F08 must still deliver bounded worker pool/queue management, constrained environment/path policy, child-process/network policy, stream capture, host-side output schema validation, health checks/circuit breaker, redaction, packaged module asset verification and production protocol/crash/concurrency tests.
