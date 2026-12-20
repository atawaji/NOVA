# Phase 0 Technical Spikes

## Spike A — PowerShell runtime
Compare PowerShell SDK/runspaces in-process with a worker process. Measure startup, warm invocation, memory, cancellation, error isolation, packaging, .NET compatibility and module loading. Build a proof that invokes one harmless test function with typed input and validates structured output.

## Spike B — WinUI build workflow
Create minimal WinUI 3 app and prove restore/build/debug/package from the chosen VS Code-centered workflow. Document any Visual Studio/Windows SDK components required.

## Spike C — CIE adapter
Build a small console test harness that references actual CIE assemblies, creates two sessions, interprets one known intent and one clarification case, and demonstrates no OS action.

## Spike D — Capability boundary
Create one read-only capability and one mocked write capability. Prove plan validation, authorization, confirmation, cancellation and audit event flow.

## Spike E — SQLite
Prototype migrations, transaction handling, repository tests, backup/restore and schema version rejection.

## Spike completion
Each spike records environment, source revision, exact commands, measured results, limitations and a recommendation. No unsupported claim is accepted as evidence.
