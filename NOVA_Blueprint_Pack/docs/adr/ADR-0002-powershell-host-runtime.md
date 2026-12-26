# ADR-0002 - PowerShell host runtime and version baseline

Date: 2026-12-20
Status: Accepted for the Phase 0 production runtime baseline. Implementation of F08
remains pending; this ADR selects the runtime, protocol direction and target version.
Related: `docs/DECISION_REGISTER.md` items 2 and 3, `docs/POWERShell_HOST_PROTOCOL.md`,
`plans/F08_powershell_automation_host_implementation_plan.md`,
`plans/PHASE_0_TECHNICAL_SPIKES.md`, `docs/PHASE_0_BASELINE_REPORT.md`.

## Context

The blueprint requires PowerShell as a first-class automation plane reached only
through the NOVA host. Phase 0 had to compare the in-process PowerShell SDK/runspace
model with an out-of-process worker, choose a PowerShell version/module target that
builds on NOVA's `net10.0` baseline, and prove that raw commands, unapproved
functions and malformed protocol traffic are rejected.

## Options compared

| Option | Strengths | Costs / risks observed |
|---|---|---|
| In-process SDK runspace (Microsoft.PowerShell.SDK 7.6.11) | Lowest cold start and warm latency; shared process; simple packaging | No process crash isolation; cancellation must interrupt a runspace and depends on cooperative/abort behaviour; a host-fatal failure takes the app down |
| Out-of-process worker (`pwsh` + JSON protocol) | Real OS process boundary; cancellation/timeout can terminate the worker tree and start a fresh one; errors cannot crash the host | Higher cold start and warm latency; need protocol framing, worker lifecycle, health checks and asset deployment |

## Evidence (measured 2026-12-20, Windows 10.0.26300 x64, .NET runtime 10.0.16)

Commands (from repository root):

```powershell
dotnet build spikes\NOVA.Spike.PowerShell\NOVA.Spike.PowerShell.csproj -c Release
dotnet spikes\NOVA.Spike.PowerShell\bin\Release\net10.0\NOVA.Spike.PowerShell.dll `
  --pwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe --iterations 25 `
  --report artifacts\phase0\spike-a-report-pwsh7611.json
```

The full verification pipeline also ran Spike A against the installed `pwsh` 7.7.1
and passed. Target evidence uses portable PowerShell **7.6.11**:

- In-process (`Microsoft.PowerShell.SDK` 7.6.11, engine 7.6.0.500): cold-start median
  **27.643 ms** (3 samples), warm median **0.432 ms**, p95 **0.550 ms** (25 samples),
  host working set **95.79 MB** after warm-up.
- Worker (`pwsh` 7.6.11 Core): cold-start median **1,264.69 ms** (3 samples), warm median
  **1.796 ms**, p95 **2.591 ms** (25 samples), worker working set **98.8 MB**, private
  memory **39.81 MB** after warm-up.
- Functional proof for both paths: typed input (`text`, `repeat`), structured output
  validated against the protocol schema, unapproved function rejected, invalid typed
  input rejected, raw `rawCommand` request field rejected, malformed JSON rejected,
  worker survives rejected requests, module SHA-256 mismatch rejects worker startup.
- Error isolation: a failing allowlisted function returns a normalized `Failed`
  result and both paths remain usable afterwards.
- Cancellation/timeout: in-process cancellation returned in **264.80 ms** and needed a
  fresh runspace; worker cancellation returned in **295.06 ms**, killed the worker
  process and recycled with a fresh worker; host timeout returned in **293.55 ms**
  and terminated the worker. In-process timeout returned in **276.36 ms**.
- Protocol surface: UTF-8 JSON lines over stdin/stdout, 65,536-byte line/response
  limit, no network listener, stdout reserved for protocol messages, module files
  hashed before ready, only three harmless allowlisted functions exported.
- Pester: `tests/PowerShell/NovaSpikeModule.Tests.ps1` **11 passed, 0 failed**.
  PSScriptAnalyzer: **0 findings** across 7 NOVA-owned PowerShell files.

## Decision

1. **Out-of-process worker is the production default** for user-facing and
   automation capabilities. The host owns worker lifecycle, bounded concurrency,
   timeouts, cancellation by process-tree termination and recycle, protocol validation
   and output validation. The in-process SDK path is retained only as an optional
   path for host-internal trusted modules or where measured latency justifies it;
   it is never used for untrusted or review-pending modules.
2. **Target PowerShell 7.6.11.** NOVA-owned host/test projects reference
   `Microsoft.PowerShell.SDK` `7.6.11` (the line that targets `net10.0`) and the worker
   target is PowerShell 7.6.11 Core. PowerShell 7.7.1 also passed Spike A but its SDK
   line targets `net11.0`, which is outside NOVA's `net10.0` baseline. Moving the target
   requires a new ADR and re-running the suite on the supported Windows matrix.
3. **Protocol baseline:** length-limited UTF-8 JSON lines over stdin/stdout (or a
   private ACL-restricted named pipe in F08), no listening network port, allowlisted
   `moduleId`/`functionId`, typed parameter validation on both host and worker sides,
   module SHA-256 verification before ready, structured response validation at the
   host, and safe redacted error messages without raw parameter echo.
4. **Packaging requirement for F29/F08:** ship the worker script and reviewed modules
   as integrity-verified package assets. The worker runtime must be either bundled
   under a pinned compatibility policy or declared as a checked prerequisite; this
   ADR does not approve relying on an arbitrary system PowerShell installation.

## Security impact and limitations

- The process boundary is a strong crash/timeout/cancellation boundary, not a
  security sandbox by itself. The worker still runs with the user's token. F08 must
  add constrained environment/path policy, child-process and network policy where
  applicable, bounded worker pools/queues and circuit-breaker behaviour.
- Module hash verification prevents accidental drift; it is not a substitute for
  signed modules or release signing, which remain F29 work.
- Spike A proves the design direction and protocol skeleton only. It is not a
  production host implementation and does not claim F08 complete.

## Consequences

- Accepted latency cost: warm worker calls are roughly 4x the in-process median and
  cold start is about 1.2 s, paid for process isolation and reliable recycle.
- F08 must implement worker pool/queue management, structured stream capture,
  constrained execution, output schema validation and packaged asset layout.
- Decisions 2 and 3 in `docs/DECISION_REGISTER.md` are resolved by this ADR.

## F08 implementation addendum (2026-12-24)

F08 implements the out-of-process worker baseline in `src/NOVA.PowerShell` (`PowerShellHost`, protocol/validation/worker connection, packaged worker and `NovaHostProbe` assets) with contracts in `src/NOVA.Contracts/Automation`. The production target remains PowerShell `7.6.11` (`PowerShellHostOptions.RequiredPowerShellVersion` default) and `net10.0`; no in-process SDK path is bound.

- Worker transport is length-limited strict UTF-8 JSON lines over stdin/stdout only; no named-pipe transport was implemented and there is no network listener. Bounded worker pool/queue, per-invocation module-hash recheck, worker-script hash pinning, timeout/cancellation process-tree recycle, crash/protocol/output recovery, circuit breaker/health snapshot, host-side output-schema validation and privacy-safe audit events are implemented and tested.
- The worker uses FullLanguage with static script/manifest policy scanning, SHA-256 pins, strict function/parameter allowlists, typed binding, constrained environment/working directory and global cmdlet overrides for child process, network, script execution, filesystem writes and system changes. ConstrainedLanguage was evaluated and found infeasible for the protocol's JSON/collection operations; this remains defense in depth, not a security sandbox, and the worker runs with the user's token.
- Packaged worker/module assets are copied to app output/publish with pinned SHA-256 hashes and verified by tests. F08 did not bind the host to production capability implementations or `AppServices`; F09 later bound separate Windows `system.info.read`/`application.launch` capabilities. The 2026-12-26 Phase 4 completion slice bound the harmless built-in `host.probe.echo` capability to the approved packaged `nova.host.probe`/`Get-NovaHostProbeEcho` function through `PowerShellProbeEchoCapability`, composed lazily in `AppServices` with bounded disposal on window close and proven end-to-end through registry/preflight/deny-by-default authorization/executor/verification; other PowerShell-backed capabilities remain unbound. CLI/UI work remains F22. Bundled/pinned PowerShell runtime deployment, worker asset signing, MSIX clean-VM launch and update validation remain F29, consistent with the original decision. Existing Spike A measurements remain the performance baseline; F08 tests verify lifecycle/reliability rather than re-benchmarking latency.