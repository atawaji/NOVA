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

## Production host implementation (2026-12-24)
F08 implements the protocol in `src/NOVA.PowerShell` with contracts in `src/NOVA.Contracts/Automation` and the packaged worker at `src/NOVA.PowerShell/assets/worker/NovaPowerShellWorker.ps1`.

- **Transport and framing:** out-of-process `pwsh` worker launched with `-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File <worker>`; no shell, no command text, no network listener. Requests and responses are single strict UTF-8 JSON lines on stdin/stdout with a 65,536-byte limit; stdout is protocol-only, stderr is drained and discarded. Strict JSON rejects comments, trailing commas, duplicate fields, wrong field sets and invalid UTF-8. No named-pipe transport was implemented in F08.
- **Handshake:** the worker reads its approved module configuration from `NOVA_PS_HOST_CONFIG` (bounded to 16,384 bytes), verifies module file SHA-256 hashes and export allowlist, then emits `Ready` (protocol version, module ID/version, manifest/script hashes, PowerShell edition/version) or `InitFailed` with a safe code. The host validates protocol version, module identity/version/hashes, `PSEdition=Core`, PowerShell major version 7 and exact configured version (default `7.6.11`).
- **Request schema:** fields are exactly `schemaVersion` (1), `correlationId` (safe 1-64 character identifier), `moduleId`, `functionId`, typed `parameters` object and `timeoutMs` (100-300000). Unknown fields such as raw command text are rejected; the host-side contract cannot represent a raw command. Type/range/length/required parameter validation runs on both host and worker before invocation.
- **Response schema:** fields are exactly `schemaVersion`, `correlationId`, `status`, `data`, `warnings`, `errorCode`, `safeMessage`, `startedUtc`, `durationMs`, `moduleId`, `moduleVersion`, `functionId`. Statuses are `Succeeded`, `Failed`, `Rejected` or `Cancelled`; the host rejects mismatched correlation/module/version/function or malformed responses and recycles the worker. Host-side structured output validation requires one object with exactly the declared output fields, required fields present, exact primitive kinds and bounded string lengths.
- **Streams and redaction:** verbose, debug, information, progress and error stream content is not returned. Warnings are replaced with fixed `function_warning_redacted` markers (max 16; overflow marker `warnings_truncated`). Function errors map to safe codes/messages; policy-blocked operations return typed codes and no diagnostics or raw input. Host results never echo parameters or raw exceptions.
- **Lifecycle and reliability:** per-invocation module hash recheck with idle-worker eviction, pre-start worker script hash recheck, bounded worker pool (1-8) and queue (1-128, overflow `queue_full`), per-request timeout and cancellation (process-tree kill and recycle; `OutcomeUncertain=true`, `IsRetrySafe=false`), crash/protocol/output failure recycle and recovery (`worker_crashed`, `protocol_invalid`, `output_invalid`), consecutive-failure circuit breaker (`Closed/Open/HalfOpen`, `circuit_open`/`circuit_half_open`) and `GetHealth` counters. Validation/module/policy rejections are retry-safe and non-uncertain; ordinary function failures are non-retry-safe; only non-side-effecting success is retry-safe.
- **Environment and paths:** worker environment is cleared and rebuilt with only OS root variables, scratch `TEMP`/`TMP`, empty `PSModulePath`, telemetry opt-outs, `NOVA_PS_HOST_CONFIG` plus PowerShell runtime additions (`PATH`, `PATHEXT`, `PSExecutionPolicyPreference`). Working directory and TEMP/TMP are an owned per-host scratch directory under `%LOCALAPPDATA%\NOVA\powershell-host\<guid>` (or an explicit absolute directory). Approved module directories must be absolute, non-reparse, contain only the manifest and root script, match pinned SHA-256 hashes, declare the approved `RootModule`, and contain no blocked loading directives or policy-blocked script tokens.
- **Policy limitation:** the worker runs FullLanguage because ConstrainedLanguage blocks the required JSON/collection/method operations. Static policy scanning, hash pins, strict export/function allowlists, typed binding, constrained environment and global cmdlet overrides (child process, network, script execution, filesystem write, system change) are defense in depth, not a sandbox; the worker runs with the user's token. Packaged/runtime-bundled worker launch, signing and clean-VM validation remain F29.

## Production capability binding (2026-12-26)
`host.probe.echo` v1.0.0 (built-in metadata; category `Diagnostics`, permission `host.probe.invoke`, `ReadOnly`, no confirmation, idempotent, cancellable, 15 s timeout) is bound to the approved packaged `nova.host.probe` v1.0.0 function `Get-NovaHostProbeEcho` through `PowerShellProbeEchoCapability` (`NOVA.PowerShell`) using the typed `PowerShellInvocationRequest` contract only (parameters `Text` 1-512 chars from `text`, optional `Repeat` 1-5 from `repeat`; no raw command/script field). `AppServices` composes the bridge with a lazy `PowerShellHost` factory using the packaged worker script/hash, required PowerShell `7.6.11` and packaged probe module; the host is created on first invocation and disposed with bounded best-effort shutdown on window close. The bridge validates correlation and host response identity (`schemaVersion`, `correlationId`, module `nova.host.probe` v1.0.0, function `Get-NovaHostProbeEcho`), verifies the exact four declared echo outputs (`schemaVersion=1`, trimmed `text`, matching `repeat`, `length=text.Length*repeat`), maps rejected/failed/cancelled/timed-out/uncertain outcomes to bounded safe codes/messages and propagates caller cancellation. Missing runtime or host-construction failure returns `Failed powershell_host_unavailable` without raw diagnostics and never affects application startup. Other PowerShell-backed capabilities remain unbound.