# Test Strategy

## Layers
- Unit: normalizers, schemas, validators, scoring adapters, policy rules and pure functions.
- Contract: C# capability DTOs and PowerShell output schemas.
- Pester: module functions, parameter validation, failure paths and side-effect boundaries.
- Integration: CIE-to-plan-to-registry-to-authorizer-to-adapter pipeline.
- Windows integration: actual supported Windows APIs, process and filesystem behaviour.
- UI: navigation, keyboard, screen-reader metadata and operation states.
- Security: injection, path traversal, privilege boundary, plugin trust and log redaction.
- Performance: startup, interpretation latency, runspace warm-up, memory and concurrent sessions.

## Test safety
Use temporary directories, disposable test processes, mock adapters and virtualized test environments. Never run destructive tests against a user's real files or machine state.

## Quality gates
No merge with failing tests, unreviewed PowerShell, missing permission tests, unversioned schema changes, or undocumented architecture changes. Record exact environment and commands for integration tests.
