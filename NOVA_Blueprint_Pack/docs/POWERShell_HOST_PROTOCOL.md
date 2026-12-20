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
