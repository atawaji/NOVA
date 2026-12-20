# PowerShell Host Protocol

## Purpose
Define the single supported boundary between NOVA execution and PowerShell automation modules.

## Invocation
The host accepts a registered module/function ID plus a typed input object, execution context, timeout, cancellation token and approved resource scope. It rejects raw command text and unknown functions.

## Structured result
`schemaVersion`, `correlationId`, `status`, `data`, `warnings`, `errorCode`, `safeMessage`, `startedUtc`, `durationMs`, `moduleId`, `moduleVersion`, `functionId`.

## Host responsibilities
Resolve trusted module path; validate module hash/version; initialize a clean runspace/worker; apply constrained environment; bind typed parameters; capture streams; enforce timeout/cancellation; validate output; redact diagnostics; dispose/recycle execution resources.

## Worker fallback
If out-of-process, use a length-limited UTF-8 JSON request/response protocol over standard input/output or a private named pipe with ACLs. Do not expose a listening network port. Standard output is protocol-only; diagnostic streams are separate. Reject oversized, malformed or duplicate responses.

## Reliability
Use bounded concurrency, queue limits, worker health checks and circuit-breaker behaviour. Never automatically retry a capability with side effects unless it declares and proves idempotency.

## Phase 0 protocol proof (2026-12-20)
`docs/adr/ADR-0002-powershell-host-runtime.md` selects the out-of-process worker as the production default and PowerShell `7.6.11` / `Microsoft.PowerShell.SDK 7.6.11` as the target.

The Spike A prototype (`spikes/NOVA.Spike.PowerShell/`) proved the baseline protocol shape on `net10.0`:

- UTF-8 JSON lines over standard input/output with a 65,536-byte line/response limit; no network listener; standard output carries protocol messages only.
- Requests name an allowlisted module/function ID and typed parameters. Raw `rawCommand` fields, unapproved functions, invalid typed input, malformed JSON and module SHA-256 mismatch were rejected. A rejected request did not prevent later valid requests in the same worker.
- Failed allowlisted functions returned a normalized structured `Failed` result without crashing the host. Cancellation and timeout killed/recycled the worker (about 295 ms for worker cancellation, 294 ms host timeout) and in-process cancellation/timeout needed a fresh runspace (about 264-276 ms).
- Module metadata recorded schema version `1`, transport, max line size, module ID/version/SHA-256 and the three allowed functions (`Get-NovaSpikeEcho`, `Test-NovaSpikeSlow`, `Test-NovaSpikeFailure`).
- Pester 11/0 and PSScriptAnalyzer 0 findings; the worker target is portable `pwsh 7.6.11`.

These are spike results, not the production host. F08 must add constrained environment/path policy, child-process and network policy, bounded worker pool/queue and concurrency limits, health checks/circuit breaker, stream capture, strictly validated host-side output schemas, safe redacted diagnostics, optional ACL-restricted named pipe transport and packaged worker/module asset verification. Process isolation alone is not a security sandbox.
