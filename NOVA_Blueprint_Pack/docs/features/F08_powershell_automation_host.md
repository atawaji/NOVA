# F08 — PowerShell Automation Host

## Requirement
First-class PowerShell execution runtime for approved module functions under NOVA policy.

## User experience
The feature must expose clear state, useful feedback, accessible controls, and a safe failure path. It must use the shared NOVA contracts rather than creating a parallel execution mechanism.

## Architecture
Implement behind a service/interface in the appropriate component. UI code calls application services; application services coordinate contracts; adapters perform only their declared operation. PowerShell is permitted where the hybrid architecture assigns it, but must use the approved host protocol.

## Security and privacy
Apply least privilege, validate all inputs and outputs, avoid sensitive logging, and re-check permissions at execution time. Side effects require an explicit risk classification and confirmation policy.

## Dependencies
See `plans/MASTER_IMPLEMENTATION_ROADMAP.md` and the feature-specific plan.

## Acceptance criteria
Only named approved functions run; raw command strings are rejected; structured results validated.

## Implementation status (2026-12-24) - Done
- **Contracts:** `NOVA.Contracts.Automation` defines the bounded host protocol contract (`PowerShellHostContract`, protocol/schema v1, target PowerShell `7.6.11`), typed values/requests with no raw command or script field, typed structured results with uncertainty/retry-safety flags, host health/circuit snapshot, `IPowerShellHost` and optional privacy-safe `IPowerShellHostAuditSink`.
- **Host:** `src/NOVA.PowerShell` implements `PowerShellHost` with option validation, integrity-pinned approved module catalog, worker script hash verification, bounded worker pool and queue, timeouts, cancellation with process-tree termination and worker recycle, crash/malformed-output recovery, circuit breaker, `GetHealth`, host-side typed output-schema validation and privacy-safe audit events. Only named approved module functions with declared typed parameters can be invoked; raw command strings are not representable and injection-style function names/extra parameters are rejected before any worker starts.
- **Worker:** the packaged out-of-process worker uses length-limited UTF-8 JSON lines over stdin/stdout (no network listener), validates module hashes/exports and request schema, binds only declared typed parameters, invokes only the allowlisted function, blocks child-process/network/script-execution/filesystem-write/system-change cmdlets with typed policy codes, constrains environment/working directory, captures streams without returning raw content and redacts warnings/errors. The worker runs FullLanguage because ConstrainedLanguage blocks the required JSON/collection operations; static policy scanning, SHA-256 pins, allowlists, typed validation and global cmdlet overrides are defense in depth, not a security sandbox.
- **Assets:** worker script and harmless `NovaHostProbe` review module are copied to app build/publish output and pinned by SHA-256; `NOVA.App` references `NOVA.PowerShell` only for asset flow and does not compose the host yet (`AppServices` still stops unbound/PowerShell-backed plans at `implementation_unavailable`; F09 binds only separate Windows system-info and application-launch adapters).
- **Tests:** 48 xUnit host/protocol/output/catalog/integration tests plus 15 new Pester probe/policy tests (26 Pester total), PSScriptAnalyzer 0 findings across 12 PowerShell files, full Release suite 317 passed/0 failed, CIE 191 passed unchanged and the full verification pipeline passed. See `plans/F08_powershell_automation_host_implementation_plan.md` for evidence.
- **Deferred:** PowerShell host capability binding, CLI/UI surface (F22), bundled/runtime-verified worker launch, signing, clean-VM and packaged MSIX runtime validation (F29), and optional named-pipe transport. (F09 later delivered separate Windows `system.info.read`/`application.launch` adapters without binding the PowerShell host.)