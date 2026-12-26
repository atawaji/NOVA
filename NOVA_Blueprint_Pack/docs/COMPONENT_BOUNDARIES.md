# Component Boundaries and Dependency Rules

## Logical components
1. Presentation: WinUI views, view models, theme and accessibility.
2. Application Core: lifecycle, dependency composition, commands, event bus.
3. Language: CIE adapter, conversation/session services, interpretation mapping.
4. Contracts: capability metadata, input/output schemas, plans, results, audit records.
5. Registry: capability discovery, versioning, enablement and policy metadata.
6. Security: authorization, confirmation, policy evaluation and consent.
7. Execution: plan validation, orchestration, cancellation, retries and verification.
8. Windows Adapters: C# native APIs and PowerShell-backed capabilities.
9. PowerShell Host: runspace/process lifecycle and marshalling.
10. Storage: SQLite repositories, migrations, settings, history and backups.
11. Automation: workflows, scheduler, triggers and run history.
12. Extensions: plugin manifests, compatibility and permission grants.

## Dependency direction
Presentation -> Application Core -> Contracts/services. Language may create declarative plans but cannot call Windows adapters. Registry and execution depend on contracts. Adapters implement contracts and cannot bypass the execution gate. PowerShell host is called only by approved adapters. Storage is accessed through repositories. No circular references.

## Suggested solution projects
NOVA.App, NOVA.Core, NOVA.Contracts, NOVA.Language, NOVA.CIEAdapter, NOVA.Registry, NOVA.Security, NOVA.Execution, NOVA.Windows, NOVA.PowerShell, NOVA.Storage, NOVA.Automation, NOVA.Voice, NOVA.CLI, NOVA.Tests.*

## PowerShell repository layout
`automation/modules/<Domain>/<Module>.psm1`, adjacent `.psd1` manifest, `schemas/`, `tests/`, and `docs/`. Shared scripts must be functions, not top-level interactive scripts. No script should perform work merely by being imported.

## Boundary enforcement
Use project references, architecture tests, module manifest checks, static script analysis, API contract tests, and code review. Any exception requires an ADR.

## Phase 1 implementation mapping (2026-12-21)
- `src/NOVA.App`: WinUI presentation shell (`Pages/*`, `Services/AppServices`, `Services/RoutePageMap`). Views call application services; no view invokes process or PowerShell APIs.
- `src/NOVA.Core`: application services for navigation, settings and activity (`Navigation/`, `Settings/`, `Activity/`). References only `NOVA.Contracts`.
- `src/NOVA.Contracts`: shared navigation, settings and activity DTOs/contracts; references no engine, host or Windows App SDK assembly.
- `src/NOVA.Language`: CIE adapter (`CieLanguageService`, `InterpretationMapper`, `CreateDefault()` factory). References CIE and is the only NOVA project that constructs engine types; never executes OS actions.
- `src/NOVA.Contracts`: shared navigation, settings, activity and language DTOs/contracts; references no engine, host or Windows App SDK assembly.
- `tests/NOVA.Core.Tests`: 45 tests including architecture boundary checks over Core, Contracts and App pages plus a check that `NOVA.Core` references neither `NOVA.Language` nor CIE.
- PowerShell host, Windows adapters, capability registry and execution gate remain later phases; the shell has no execution path.

## F03 implementation mapping (2026-12-21)
- `NOVA.Contracts.Language` owns interpretation/session/interaction contracts; `NOVA.Language` adapts the unmodified CIE engine and is the only project referencing CIE.
- `NOVA.Core.Language.LanguageInterpretationService` coordinates the language contract with activity auditing, timeout/cancellation and session recovery; it depends only on `NOVA.Contracts` and `NOVA.Core` services.
- `NOVA.App` is the composition root: `AppServices` constructs `CieLanguageService.CreateDefault()` behind `LanguageInterpretationService`, and `AssistantPage` calls only that application service. Views never touch CIE or execute proposals; proposals are display-only and labeled unverified/not executed.
- Architecture tests enforce: contracts do not reference CIE; the language adapter references no process/PowerShell/CLI assembly; language contracts expose no execution-named members; Core/Contracts/App pages contain no process/PowerShell API usage; Core does not reference Language/CIE.

## F04 implementation mapping (2026-12-22)
- `NOVA.Contracts.Language` adds typed session-control and correction/expiry result metadata only; no execution members or OS assemblies.
- `NOVA.Core.Language.LanguageInterpretationService` remains the sole owner of the active conversation session, adding idle-context expiry, explicit abandon that preserves session usability and explicit correction that clears pending context before fresh interpretation. Durable vocabulary learning stays out of Core/F04 and is deferred to F17.
- `NOVA.App/Pages/AssistantPage` renders clarification prompts, validation errors, expiry/reset/abandon states and explicit correction controls through `AppServices.Language` only; proposals remain display-only and labeled NOT executed. CIE remains unmodified and is never referenced outside `NOVA.Language`.

## F02 implementation mapping (2026-12-22)
- `NOVA.Contracts.Conversation` holds display/history DTOs only: entry kinds, structured action card/step records, snapshots, progress updates and turn/control result wrappers. Conversation contracts expose no execution-named members, OS APIs or engine references; architecture tests enforce this.
- `NOVA.Core.Conversation.ConversationService` composes the F03/F04 `LanguageInterpretationService` (no direct CIE reference) and owns only bounded, session-scoped, in-memory history plus response/action-card composition. It adds no durable storage and no execution path; F16 owns persistent memory and F17 owns vocabulary learning.
- `NOVA.App` composes `ConversationService` in `AppServices`; `AssistantPage` calls only `AppServices.Conversation` and never touches CIE, process/PowerShell APIs or execution services. Proposed operations are rendered as display-only cards marked NOT executed with language-configuration claims explicitly untrusted.

## F17 vocabulary learning mapping (2026-12-22)
- `NOVA.Contracts.Learning` owns review states, versioned vocabulary/correction snapshots, mutation/load results and the `IVocabularyLearningService`/`IVocabularyLearningStore` ports; it exposes no execution-named members or OS/process references.
- `NOVA.Core.Learning` owns `VocabularyLearningService` (validation, normalization, review transitions, persistence fallback, privacy-safe activity) and `VocabularyDatabase` (versioned SQLite storage at `DataDirectory/learning/vocabulary.db`). Core has no direct engine reference; the adapter port is implemented by `NOVA.Language.CieLanguageService`, the only project touching CIE.
- `NOVA.Language.CieLanguageService` maps CIE learning state and provides the approved-phrase bridge only for otherwise-unknown, non-question/negated/past/conditional utterances; even then it returns declarative intent hints/plans through the normal planner and never executes anything. `InterpretationMapper` builds learned plan/recognized envelopes without embedding raw phrase text.
- `NOVA.App` composes one shared `CieLanguageService` in `AppServices`, loads `Vocabulary` at startup, and `AssistantPage` calls only `AppServices.Vocabulary`; it never touches CIE, `NOVA.Language`, process/PowerShell APIs or execution services. Architecture tests guard the contract and layer boundaries; CIE remains unmodified.

## F05 capability registry mapping (2026-12-22)
- `NOVA.Contracts.Capabilities` holds capability metadata, resolution results, manifest diagnostics/snapshot and `ICapabilityRegistry`; it exposes no execution-named members or OS/process references (enforced by `ArchitectureBoundaryTests`).
- `NOVA.Core.Capabilities` holds the built-in metadata catalog, strict validator, declarative manifest loader and thread-safe `CapabilityRegistry`. Core depends only on `NOVA.Contracts` and its own activity abstraction; it never references CIE, PowerShell hosting or Windows adapters and never executes a capability.
- `NOVA.App` composes `CapabilityRegistry` in `AppServices`, loads `DataDirectory/capabilities` at startup, and `CapabilitiesPage` (mapped to the Capabilities route) reads snapshots/load results only through `AppServices`/`ICapabilityRegistry`. The placeholder for that route was replaced; all other unimplemented routes still use `PlaceholderPage`.

## F06 planning and execution mapping (2026-12-23)
- `NOVA.Contracts.Execution` holds declarative plan/validation/authorization/execution contracts, verification/progress models and the `IPlanAuthorizer`, `IPlanStepVerifier`, `ICapabilityImplementation` and `ICapabilityImplementationLookup` ports. It contains no process/PowerShell APIs; proposal mapping helpers keep language/conversation output untrusted.
- `NOVA.Core.Execution` owns `PlanPreflightValidator` (registry-backed validation and canonical hashing), `PlanDependencyResolver`, `PlanCanonicalizer`, `PlanExecutor` (preflight/authorization/implementation gates, ordered steps, timeout/cancellation, progress and verification), `DenyAllPlanAuthorizer`, `DeclaredOutputStepVerifier`, `CapabilityImplementationRegistry` and the application-facing `PlanPipelineService`. Core depends only on `NOVA.Contracts` and its activity abstraction; planning stays separate from NLP (`NOVA.Language`/CIE) and from adapters.
- `NOVA.App` composes `AppServices.Plans` with the deny-all authorizer and an empty implementation registry at F06; `ConsolePage` (Console route) showed proposal inspection, preflight and the execution-gate denial. Architecture tests prohibit process/PowerShell APIs in Core/Contracts/pages, prohibit conversation and capability layers referencing execution namespaces, and guard conversation/capability contracts against execution-named members.

## F07 authorization and confirmation mapping (2026-12-23)
- `NOVA.Contracts.Authorization` holds permission, confirmation and audit-decision contracts and service/store ports; it exposes no execution-named members or OS/process APIs (enforced by `ArchitectureBoundaryTests`).
- `NOVA.Core.Authorization` owns `PlanPolicyEngine`, `SqlitePermissionStore`, `PermissionService`, `ConfirmationService`, `PlanAuthorizer` and `AuthorizationSyntax`. Core depends only on `NOVA.Contracts` and its activity abstraction; permission storage and confirmation token hashing stay out of presentation and adapters. `PlanAuthorizer` is the production `IPlanAuthorizer` wired by `AppServices`, with fresh fail-closed permission reads per decision and no dependency on language/CIE or process/PowerShell APIs.
- `NOVA.App` composes `Permissions`, `Confirmations` and `Plans` in `AppServices`; `ConsolePage` (Console route) exposes declared-permission Grant/Revoke controls and exact-plan confirmation review through application services, presenting an in-memory token only to one matching execution-gate check and clearing it afterward. No view or authorization service invokes a capability implementation; production binds the F09 Windows `system.info.read` and `application.launch` implementations and the harmless F08 `host.probe.echo` PowerShell probe (2026-12-26), and all other capabilities remain fail-closed at `implementation_unavailable`. Architecture tests guard authorization contracts and the permission layer's execution independence.

## F08 PowerShell host mapping (2026-12-24)
- `NOVA.Contracts.Automation` holds the protocol constants, typed parameter/request/result DTOs, host health/circuit snapshot and `IPowerShellHost`/`IPowerShellHostAuditSink` ports; it exposes no raw command string, process API or engine reference (architecture tests keep `System.Diagnostics.Process`, `System.Management.Automation` and execution members out of `NOVA.Contracts`).
- `NOVA.PowerShell` implements the only runtime allowed to host PowerShell: approved module catalog/policy/hash validation, out-of-process worker lifecycle and protocol parsing, worker pool/queue, circuit breaker, host-side output validation, redaction and audit mapping. It references only `NOVA.Contracts`; it does not reference `NOVA.Core`, `NOVA.Language`, CIE or the WinUI app. Packaged worker/module assets live under `src/NOVA.PowerShell/assets` and copy to build/publish output.
- `PowerShellProbeEchoCapability` (added 2026-12-26) is the only production `ICapabilityImplementation` in `NOVA.PowerShell`; it bridges `host.probe.echo` v1.0.0 to the approved packaged `Get-NovaHostProbeEcho` function only over typed `IPowerShellHost` requests/results, with lazy owned-host creation in `AppServices` and best-effort disposal on window close. No raw command/script surface exists. Other PowerShell-backed capabilities remain unbound and must route through the registry/authorization/executor when implemented; `NOVA.Core`/views remain free of process/PowerShell references.
- Tests: `tests/NOVA.PowerShell.Tests` (with `InternalsVisibleTo`; `NOVA.Core` referenced only by this test project) verifies the host, protocol, catalog, output schema, packaged assets, worker integration against the harmless `NovaHostProbe` module, probe bridge mapping/validation/lazy-disposal, Core-gated end-to-end pipeline execution (including live packaged probe) and architecture/composition boundaries (70 tests); `tests/PowerShell/NovaHostProbe.Tests.ps1` covers the probe module and worker policy tokens with Pester.

## F09 Windows integration layer mapping (2026-12-24)
- `NOVA.Contracts.Windows` holds schema v1 bounds, error codes, `WindowsAdapterOutcome`, request/result DTOs, the OS capability report and adapter ports; it carries no raw command-line/argument fields and no process/PowerShell APIs.
- `NOVA.Windows` (`net10.0-windows10.0.19041.0`, min `10.0.17763.0`, references only `NOVA.Contracts`) implements the read-only system info adapter, asset-free application lifecycle adapter, safe allowlisted application catalog, bounded known-folder shell adapter, local notification adapter, OS capability detector and the two capability bridges (`system.info.read`, `application.launch`) plus shared outcome mapping. It does not reference `NOVA.Core`, `NOVA.Language`, CIE, PowerShell host or app pages.
- `NOVA.App` references `NOVA.Windows`; `AppServices` exposes the detector, adapters and catalog and registers the two Windows capability bridges in the production `CapabilityImplementationRegistry` alongside the lazily composed F08 `host.probe.echo` bridge (2026-12-26), so native operations route through registry/preflight/authorization/confirmation/executor with consistent typed contracts while other capabilities fail closed. `NOVA.Core`/pages remain free of process/PowerShell APIs and pages do not reference `NOVA.Windows`.
- `tests/NOVA.Windows.Tests` verifies contracts, detection, adapters with injected side-effect boundaries/temp directories, catalog, bridges, registry/executor integration (permission denial, confirmation, cancellation, unbound fail-closed, privacy) and architecture boundaries (references, raw command-line properties, page isolation).