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
