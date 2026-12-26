# Hybrid C# + PowerShell Architecture

## Core decision
NOVA is a **C#/.NET + PowerShell hybrid**. Both languages are central and intentionally complementary.

### C# ownership — application/control plane
- Desktop application, navigation, view models, accessibility and lifecycle.
- Domain contracts, capability registry, planning, authorization and execution coordination.
- CIE integration, session ownership, typed DTOs and validation.
- Persistence, configuration, audit events, diagnostics and update orchestration.
- Native Windows API adapters where strongly typed APIs provide better safety or performance.
- PowerShell host lifecycle, runspace pool management, policy application, input/output marshalling and cancellation.

### PowerShell ownership — automation/Windows operations plane
- Reviewed, versioned automation modules for Windows tasks.
- Administrative and system discovery tasks where PowerShell cmdlets are the best native interface.
- Composable task scripts with explicit parameter contracts and structured results.
- Workflow task implementations and operator-facing diagnostic scripts.
- Development, packaging, validation and maintenance tooling.

## Runtime topology
WinUI 3 app (C#) -> Application Core -> CIE Adapter -> Plan Validator -> Capability Registry -> Authorization Gate -> Execution Coordinator -> typed adapter. A capability may route to a native C# adapter or to a named PowerShell module function. Both return the same `CapabilityResult` contract.

## PowerShell hosting
Prefer in-process PowerShell SDK/runspaces when compatible with the selected .NET runtime and Windows deployment model. If dependency/runtime constraints make that unsuitable, use a narrowly scoped out-of-process worker with a versioned JSON-RPC/stdin-stdout protocol. This is a decision gate, not an excuse to use `powershell.exe -Command` with interpolated user strings.

## Script contract
Each operation has a manifest: capability ID, module/version, exported function, typed input schema, output schema, permissions, risk, timeout, supported OS versions, idempotency, cancellation and verification. Scripts receive structured parameters and emit structured results. Human-readable host output is supplementary only.

## Isolation and concurrency
Use dedicated runspaces or a bounded pool; never share mutable session state across conversations. Set execution policy and language restrictions as defense-in-depth, not as the only security boundary. Restrict module paths, environment variables, filesystem scope and child-process creation. Kill/recycle unhealthy workers. Do not grant ambient administrator rights.

## Error model
Normalize PowerShell errors, terminating exceptions, non-terminating errors, timeout, cancellation, worker crash and malformed output into typed NOVA failures. Capture safe diagnostics; redact secrets and personal content.

## Interop rules
- C# passes typed DTOs/primitive values, not arbitrary command text.
- PowerShell returns JSON-compatible objects with schema version and correlation ID.
- Validate all output at the C# boundary.
- Scripts cannot self-register privileged capabilities.
- Capability registration is controlled by signed/trusted manifests or built-in catalog.
- All external side effects are performed only after the C# authorization gate.

## Why this hybrid
C# supplies strong application structure, UI integration, compile-time contracts and reliable orchestration. PowerShell supplies deep Windows automation reach and a productive task language. The boundary makes the combination deliberate instead of a loose collection of scripts.

## Phase 1 runtime slice (2026-12-21)
WinUI 3 shell (`NOVA.App`) -> `AppServices` composition root -> `NOVA.Core` navigation/settings/activity services -> `NOVA.Contracts` DTOs. Settings are stored in validated JSON under `%LOCALAPPDATA%\NOVA\settings` with a last-known-good backup; activity is stored in redacted JSON Lines at `%LOCALAPPDATA%\NOVA\activity.jsonl`. CIE is not yet wired to the shell and no PowerShell host or Windows adapter is reachable from the Phase 1 UI.

## F03/F04 language runtime slice (2026-12-22)
`NOVA.App` -> `AppServices` -> `LanguageInterpretationService` (`NOVA.Core`) -> `ILanguageService` -> `CieLanguageService` (`NOVA.Language`, the only CIE reference) -> unmodified CIE (`net8.0`). The coordinator owns the active conversation session, timeout/cancellation, idle expiry, explicit abandon/correction and privacy-minimized activity; CIE returns declarative envelopes/plans only. `AssistantPage` renders prompts/validation/outcomes and proposals labeled NOT executed through the application service; no PowerShell host, Windows adapter or execution path is reachable from the language UI. Durable vocabulary learning remains F17.

## F02 conversation runtime slice (2026-12-22)
`NOVA.App/Pages/AssistantPage` -> `AppServices.Conversation` (`NOVA.Core.Conversation.ConversationService`) -> `LanguageInterpretationService` -> `ILanguageService` -> `CieLanguageService` -> CIE. The conversation service serializes turns, maps interpretation envelopes to distinct text replies and declarative NOT-executed action cards, reports staged progress and keeps a bounded in-memory session transcript. No PowerShell host, Windows adapter, engine reference or execution path is reachable from the conversation layer; transcript storage is not durable (F16) and vocabulary learning remains F17.

## F17 vocabulary learning runtime slice (2026-12-22)
`NOVA.App/Pages/AssistantPage` -> `AppServices.Vocabulary` (`NOVA.Core.Learning.VocabularyLearningService`) -> `IVocabularyLearningStore` -> `CieLanguageService` -> CIE learning store. `VocabularyDatabase` (SQLite) persists approved/rejected/suggested phrases and correction evidence under `DataDirectory/learning/vocabulary.db`; `AppServices` loads it at startup and shares one `CieLanguageService` instance between language interpretation and learning. Recognition consults an approved phrase only when CIE returns `Unknown` with no question/negation/past/conditional signal and `UseApprovedLearning` is on; it then returns a declarative plan (slot-free intents) or a text-only clarification prompt (required-slot intents) and never overrides an existing interpretation. No PowerShell host, Windows adapter, process API, engine reference or execution path is reachable from the learning service, contracts or UI; learning writes only vocabulary database files and never executable code. CIE remains unmodified.

## F05 capability registry runtime slice (2026-12-22)
`NOVA.App` -> `AppServices` -> `CapabilityRegistry` (`NOVA.Core.Capabilities`) -> `ICapabilityRegistry` metadata -> `NOVA.Contracts.Capabilities`; declarative `*.json` manifests are read from `DataDirectory/capabilities` and validated by `CapabilityManifestLoader`. `CapabilitiesPage` renders snapshots, resolution status and diagnostics through the application service and never executes or binds an implementation. Built-in descriptors carry logical implementation references only; no PowerShell host, Windows adapter, process API, engine reference or execution path exists in the registry, its contracts or the UI. `AppServices` also records privacy-minimized `capabilities.registry.loaded`/`capabilities.manifest.rejected` activity events.

## F06 planning and execution runtime slice (2026-12-23)
`NOVA.App/Pages/ConsolePage` -> `AppServices.Plans` (`NOVA.Core.Execution.PlanPipelineService`) -> `PlanPreflightValidator`/`PlanExecutor` -> `ICapabilityRegistry` metadata + `IPlanAuthorizer` + `ICapabilityImplementationLookup` + `IPlanStepVerifier`. `PlanDraft.FromConversationActionCard` converts the latest Assistant action card into an untrusted draft; preflight resolves it against registry snapshots and produces a canonical validated plan and SHA-256 hash. At F06 completion production composition used `DenyAllPlanAuthorizer` (`authorization_policy_unavailable`) and an empty `CapabilityImplementationRegistry`, so the execution gate always denied and no step could run. F07 replaces that default with `PlanAuthorizer`, policy/permission storage and exact-plan confirmations (below). The executor revalidates plan/descriptor integrity before and after authorization, requires all implementations before the first step, enforces per-step timeout, cooperative cancellation, progress and output verification, and reports typed outcomes with retry safety; planning has no dependency on `NOVA.Language`, CIE or process/PowerShell APIs.

## F07 authorization and confirmation runtime slice (2026-12-23)
`NOVA.App/Pages/ConsolePage` -> `AppServices.Permissions` (`PermissionService` -> `SqlitePermissionStore` at `DataDirectory/authorization/permissions.db` + `ICapabilityRegistry`) and `AppServices.Confirmations` (`ConfirmationService`, in-memory hashed single-use tokens), with `AppServices.Plans` delegating authorization to `PlanAuthorizer` (`PlanPolicyEngine` + fresh permission snapshot + exact-plan confirmation consumption + privacy-safe `authorization` activity). `ConsolePage` grants or revokes declared non-privileged permissions for `local-user`, creates a deterministic review preview of the exact validated plan, issues an expiring token only for the matching preview, presents it once to the execution-gate check and clears it. Permission changes are persisted locally and immediately visible to the next authorization decision; tokens remain only as SHA-256 hashes in memory and are never logged. F09 binds `system.info.read` and `application.launch` through the F09 Windows adapters and the 2026-12-26 slice binds the harmless `host.probe.echo` probe; remaining capabilities still fail closed at the implementation gate (`implementation_unavailable`, 0 attempted steps). Neither language, CIE nor process/PowerShell APIs are reachable from the authorization services or views.

## F08 PowerShell automation host runtime slice (2026-12-24)
`NOVA.PowerShell.PowerShellHost` (`IPowerShellHost` in `NOVA.Contracts.Automation`) owns out-of-process PowerShell execution. It validates approved module descriptors and integrity pins, spawns isolated `pwsh` worker processes that speak length-limited strict UTF-8 JSON lines over stdin/stdout, bounds concurrency/queueing, enforces timeouts/cancellation/crash recovery and circuit breaking, validates structured output host-side and records privacy-safe `powershell.invocation` audit events. The packaged asset layout copies `worker/NovaPowerShellWorker.ps1` and `modules/NovaHostProbe/*` into output/publish; `NOVA.App` references `NOVA.PowerShell` so assets flow into the app package, and since 2026-12-26 `AppServices` lazily composes `PowerShellProbeEchoCapability` for the harmless `host.probe.echo` probe (`Get-NovaHostProbeEcho`). Host creation is deferred until first probe invocation and disposed on window close; `NOVA.Core`, `NOVA.Contracts` and app pages remain free of process/PowerShell APIs, and other PowerShell-backed capabilities remain unbound. The worker deliberately runs FullLanguage with static policy scanning, hash pins, allowlists, typed binding and global cmdlet overrides because ConstrainedLanguage blocks required protocol operations; it is not a security sandbox and runs with the user token.

## F09 Windows integration runtime slice (2026-12-24)
`NOVA.App` -> `AppServices` composes `NOVA.Windows` (`NOVA.Contracts.Windows` contracts): `OperatingSystemCapabilityDetector` reports versioned feature availability; `WindowsSystemInfoAdapter`, `WindowsApplicationLifecycleAdapter` with `WindowsApplicationCatalog`, `WindowsShellIntegrationAdapter` and `WindowsNotificationAdapter` expose consistent typed `WindowsAdapterOutcome` results. Only `SystemInfoCapability` (`system.info.read`), `ApplicationLaunchCapability` (`application.launch`) and (since 2026-12-26) the lazily composed `PowerShellProbeEchoCapability` (`host.probe.echo`) are registered in the production `CapabilityImplementationRegistry`; authorized/confirmed plans route through `PlanPipelineService`/`PlanExecutor` to these bridges and consistent typed outputs. The probe bridge binds typed `text`/`repeat` to approved packaged `nova.host.probe`/`Get-NovaHostProbeEcho` through `IPowerShellHost`, validates echo outputs and maps failures/uncertainty; other PowerShell-backed capabilities remain unbound (`implementation_unavailable`). Application launch accepts only a resolved allowlisted executable path (no arguments/shell execution); shell folder access is contained to known user folders; notifications use escaped toast XML and report unsupported hosts/APIs as typed outcomes. `NOVA.Contracts`, `NOVA.Core` and app pages remain free of process/PowerShell APIs; `NOVA.Windows` references only `NOVA.Contracts`.