# Implementation Plan — F06: Planning and Execution Pipeline

Priority: P0
Status: **Done** (2026-12-23) - typed declarative plan/execution contracts, registry-backed preflight validation, dependency resolution and canonical hashing, authorized fail-closed executor with timeout/cancellation/progress/verification, deny-by-default production gate, read-only Console inspection surface and tests implemented and verified. See completion evidence below.
Specification: `docs/features/F06_planning_and_execution_pipeline.md`

## Scope
Validate declarative plans and execute ordered capability steps with cancellation, timeout, progress and verification.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Implement plan DTOs, dependency resolver, preflight validator, executor, progress events, cancellation and typed outcomes. Keep planning distinct from NLP and adapters.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Plan ordering, invalid parameters, timeout, cancellation, partial failure, unknown outcome and idempotency tests.

## Acceptance gate
No plan executes until preflight and authorization complete; results are verified and reported.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.

### Discovery and completion evidence (2026-12-23)

Discovery found the F05 capability registry and metadata snapshots in place, but no production plan contracts, preflight validator, executor, authorizer port/binding or Console page. The Phase 0 Spike D (`spikes/NOVA.Spike.CapabilityBoundary/`) prototype remained validation-only and was not imported; no PowerShell host (F08), Windows adapter (F09), policy/confirmation implementation (F07), CLI (F22) or engine change was introduced. Production composition therefore wires the executor with a deny-by-default authorizer and an empty implementation registry: F06 validates and reports plans and enforces the execution gate, while real authorization/confirmations and capability implementations remain F07/F08/F09.

Delivered:
- `NOVA.Contracts.Execution` (`PlanContracts`, `PlanAuthorizationContracts`, `ExecutionContracts`): plan schema/limits, typed parameter values, drafts/steps, validation issues/results, validated plan/steps with descriptor snapshots and definition hashes, authorization request/decision/`IPlanAuthorizer`, execution request/result/statuses (`Succeeded`, `Partial`, `Failed`, `Cancelled`, `TimedOut`, `OutcomeUnknown`, `Rejected`, `Denied`), step statuses/verification/progress, `IPlanStepVerifier`, `ICapabilityImplementation`/`ICapabilityImplementationLookup`, and untrusted mappings from `PlanProposal` and `ConversationActionCard`. XML docs on public APIs; no process/PowerShell references.
- `NOVA.Core.Execution`: `PlanPreflightValidator` (registry resolution, typed parameter/range/unknown/missing checks, dependency validation and stable order, registry snapshot binding, existing-plan revalidation, privacy-safe issue codes/messages), `PlanDependencyResolver`, `PlanCanonicalizer` (tagged ordinal JSON-derived SHA-256 definition/plan hashes), `PlanExecutor`, `DenyAllPlanAuthorizer`, `DeclaredOutputStepVerifier`, `CapabilityImplementationRegistry`, `PlanPipelineService`.
- Executor safety and outcomes: revalidates integrity/hash/live descriptors before authorization and again after authorization; requires all step implementations before any step runs; fail-fast with no automatic retries; per-step descriptor timeout (30 s default, 300 s max); cooperative cancellation; isolated activity/progress failures; non-idempotent timeout/cancel/exception/unknown/invalid results report `OutcomeUnknown` and are retry-unsafe; idempotent equivalent outcomes report `TimedOut`/`Cancelled`/`Failed`; verification failures expose no outputs; activity contains only counts, hashes, risk/confirmation flags, status and safe codes.
- `NOVA.App`: `Services/AppServices` composes `Plans = new PlanPipelineService(Capabilities, new DenyAllPlanAuthorizer(), new CapabilityImplementationRegistry(), activity: Activity)`; `Services/RoutePageMap` maps `RouteIds.Console` to new read-only `Pages/ConsolePage` (latest proposal inspection, `Recheck preflight` audit action, validated plan summary/hash/ordered steps/verification strategy, `Check execution gate` returning denial with 0 attempted steps, InfoBar and accessible card names, empty/error states).
- Tests: `tests/NOVA.Core.Tests/PlanPipelineTests.cs` (28 tests) covers every required F06 scenario plus privacy, verification, concurrency and service composition; `ArchitectureBoundaryTests` adds a guard that conversation and capability service layers never reference execution namespaces (7 architecture tests).

Verification (validated Windows x64 build `10.0.26300`, Windows x64 OS `10.0.26300`, .NET SDKs `10.0.405`/`8.0.424`, target PowerShell 7.6.11):
- `eng/verify-phase0.ps1 -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe` -> **PASS** (`C:\Temp\opencode\f06-verify.log`): pack 96/96; Debug/Release builds 0 errors/0 NOVA warnings (5 pre-existing CIE warnings); NOVA tests **245 passed, 0 failed** (`NOVA.Language.Tests` 77, `NOVA.Core.Tests` 133 = 6 navigation + 16 settings + 10 activity + 7 architecture + 16 language coordinator + 15 conversation + 15 vocabulary learning + 20 capability registry + 28 plan pipeline, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18); CIE **191 passed** unmodified; Spikes A-E PASS; unsigned development MSIX publish; Pester 11/0; PSScriptAnalyzer 0 findings across 8 files.
- `eng/smoke-phase1.ps1` -> 12/12 routes exited 0 with `window-loaded` markers and 12 `shell.start` records (`C:\Temp\opencode\f06-smoke.log`), including the new `console` route.
- `winapp ui` 0.8.0 UI Automation on isolated data (`C:\Temp\opencode\f06-uia\`): Assistant `open notepad` produced a NOT-executed declarative card; Console showed the proposal and passed preflight (`plan.preflight` valid, plan hash present, risk `LowImpactWrite`, confirmation required); `Check execution gate` reported `Execution denied` / `authorization_policy_unavailable` with 0 attempted steps and retry safe; activity recorded privacy-minimized `plan.preflight`, `plan.authorization` and `plan.execution` events with no raw secrets.

Acceptance status: **MET (2026-12-23)**. No plan step runs until preflight validation and authorization both succeed, and successful step outputs are verified and reported. Limitations: production authorization policy, permission store and exact-plan confirmation tokens were F07; no real capability implementation or PowerShell/Windows adapter was bound at F06 completion (F09 later bound `system.info.read`/`application.launch` Windows adapters; the 2026-12-26 Phase 4 completion slice bound the harmless `host.probe.echo` PowerShell probe and other capabilities remain unbound; `PowerShellProbeEchoPipelineTests` now prove a declarative PowerShell plan end-to-end through the production pipeline), so the production gate denied at F06 completion; focus/risk is fail-fast with no automatic retries; no CLI surface yet (F22, decision 8 open); UI verification is automated UI Automation rather than a human Narrator/visual pass; local JSONL activity only; validated on Windows x64 build `10.0.26300` only.
