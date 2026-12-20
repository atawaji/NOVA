# Phase 0 Baseline and Verification Report

Date: 2026-12-20
Repository: NOVA (branch `main`, no remote configured)
Scope: Phase 0 - repository and technical validation, before any production feature
implementation is marked complete.

## Environment

| Component | Recorded value |
|---|---|
| OS | Windows `10.0.26300` x64 (Core/Home edition) |
| .NET SDKs | `10.0.405` (NOVA), `8.0.424` (CIE) |
| .NET runtimes | `Microsoft.NETCore.App` / `WindowsDesktop.App` `10.0.16` and `8.0.30` |
| PowerShell | `7.6.11` portable (target, used for target Spike A evidence) and `7.7.1` installed (also passed Spike A) |
| Pester / PSScriptAnalyzer | `6.3.0` / `1.25.0` |
| Windows App SDK / BuildTools | `2.7.2` / `10.0.28000.3231` (NuGet) |
| SQLite | `Microsoft.Data.Sqlite 10.0.16`, SQLite `3.54.0` |
| Visual Studio | Community 2026 installed; not invoked by the verified dotnet CLI pipeline |
| Windows SDK | `10.0.26100.0` installed; NuGet BuildTools used by WinUI spike |

Toolchain limitations observed on this host:

- `winapp` CLI could not be installed (`winget install Microsoft.winappcli` reported
  package not found). WinUI build/run/MSIX proof used the .NET CLI directly. The
  optional `.vscode` WinApp launch configuration was therefore not exercised.
- Hosted GitHub Actions has not run: the repository has no remote. The workflow
  `.github/workflows/ci.yml` runs the same `eng/verify-phase0.ps1` pipeline verified
  locally; hosted-runner parity is not yet proven.
- No clean-VM, x86, ARM64 or Windows 10 build test was performed.

## Verification pipeline

Entry point: `eng/verify-phase0.ps1` (PowerShell 7.x). On the final Phase 0 run it
was invoked with the portable PowerShell 7.6.11 as the Spike A worker:

```powershell
pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 `
  -WorkerPwsh C:\Temp\opencode\pwsh-7.6.11\pwsh.exe
```

The script runs, in order: `eng/verify-pack.ps1`; `dotnet build NOVA.sln -c Debug`;
`dotnet build NOVA.sln -c Release`; `dotnet test NOVA.sln -c Release --no-build`;
`dotnet test CIE/CIE.sln`; Spike A build + harness; Spike B Release build + MSIX
publish; Spike C build + harness; Spike D build + harness; Spike E build + harness;
Pester; `eng/check-powershell.ps1`.

## Results

### Build and .NET tests

| Check | Result |
|---|---|
| `dotnet build NOVA.sln` (Debug) | Succeeded, 0 errors; only 5 pre-existing `CIE.Core` warnings (CS0105 x4, CS8602 x1), none in NOVA-owned projects |
| `dotnet build NOVA.sln -c Release` | Succeeded, 0 errors; NOVA-owned projects 0 warnings (`TreatWarningsAsErrors`) |
| `dotnet test NOVA.sln -c Release` | **92 passed, 0 failed**: `NOVA.Language.Tests` 57, `NOVA.Spike.CapabilityBoundary.Tests` 17, `NOVA.Spike.Persistence.Tests` 18 (`net10.0`) |
| `dotnet test CIE/CIE.sln` | **191 passed, 0 failed** across 14 CIE test projects (`net8.0`), CIE unmodified |
| `eng/check-powershell.ps1` | **0 findings** across 7 NOVA-owned PowerShell files (PSScriptAnalyzer) |
| Pester `tests/PowerShell` | `NovaSpikeModule.Tests.ps1`: **11 passed, 0 failed** |
| `eng/verify-pack.ps1` | **96 pack files** indexed and hashed, 0 mismatches (after adding the Phase 0 ADRs/reports) |

### Spike A - PowerShell runtime (`docs/adr/ADR-0002-powershell-host-runtime.md`)

- In-process SDK 7.6.11: cold median 27.643 ms, warm median 0.432 ms, p95 0.550 ms,
  working set 95.79 MB.
- Worker `pwsh` 7.6.11: cold median 1,264.69 ms, warm median 1.796 ms, p95 2.591 ms,
  working set 98.8 MB, private memory 39.81 MB.
- Both paths passed typed echo/structured-output validation, invalid input and
  unapproved function rejection, error isolation, cancellation/timeout recovery.
  Worker rejected raw command fields, malformed JSON and module hash mismatch, and
  survived rejected requests.
- Recommendation: out-of-process worker production default; target PowerShell 7.6.11.

### Spike B - WinUI 3 build/packaging (`docs/adr/ADR-0003-winui-packaging-windows-matrix.md`)

- Release build succeeded (0 warnings, 0 errors) and local launch wrote
  `window-loaded`, auto-closed and exited 0.
- MSIX produced at
  `spikes/NOVA.Spike.WinUI/AppPackages/NOVA.Spike.WinUI_1.0.0.0_x64_Test/NOVA.Spike.WinUI_1.0.0.0_x64.msix`
  (60,152,432 bytes, unsigned development package). Non-fatal warning: `mspdbcmf.exe`
  missing, so no symbol package was generated.
- Validated matrix narrowed to Windows x64 build 10.0.26300. Packaged PowerShell
  worker launch, signing and clean-VM install remain F29 requirements.

### Spike C - CIE adapter console harness

- Referenced actual CIE `net8.0` assemblies through the NOVA `net10.0` adapter.
- Two isolated sessions; `open notepad` -> `ReadyForPlanning`, intent
  `application.open`, declarative capability `application.launch`; `open an application`
  -> `NeedsClarification` (application slot), follow-up `notepad` resolved in the same
  session only; cross-session follow-up rejected.
- No new OS processes, no process/automation references in `NOVA.Language`, no
  execution-named member on language contract types.
- F03 remains In progress; the harness is Phase 0 evidence, not UI/CLI delivery.

### Spike D - Capability boundary proof

- Read-only `system.info.read` and mocked write `mock.note.write` (in-memory store
  only; no real filesystem mutation).
- Canonical JSON plan hash (fixed field order, ordinal-sorted parameters, explicit
  type tags); validation rejects unknown/disabled/oversized/malformed plans; execution
  rechecks authorization and capability descriptor definition.
- Confirmation is bound to exact plan hash and principal, single-use and expiring;
  unconfirmed/changed/replayed/expired/unauthorized writes are denied without mutation.
- Cancellation before mock commit returns `Cancelled` and leaves the store unchanged.
- Audit log recorded 36 correlation-tagged lifecycle events without parameter content.
- 17 xUnit tests cover these paths plus real CIE proposal rejection and privacy.

### Spike E - SQLite persistence

- Microsoft.Data.Sqlite 10.0.16 / SQLite 3.54.0; WAL, busy timeout, two transactional
  migrations (schema v2), idempotent reopen, rollback of failed migration DDL + data,
  parameterized CRUD/search with SQL-injection and wildcard escaping, future/negative
  schema rejection before file modification, corrupt file rejection.
- Online backup/verified restore, corrupt/future backup rejection leaving destination
  untouched, 4 workers x 8 concurrent inserts = 32 rows without loss.
- 18 xUnit tests; child-prototype limitations recorded in ADR-0004 (F27 owns lifecycle
  locking, conflict preview, encryption-at-rest and final formats).

## Evidence artifacts

Generated during verification and ignored by git (`artifacts/` is gitignored):

- `artifacts/phase0/spike-a-report.json` (final pipeline run, portable `pwsh` 7.6.11)
- `artifacts/phase0/spike-a-report-pwsh7611.json` (targeted 7.6.11 run)
- `artifacts/phase0/spike-c-report.json`
- `artifacts/phase0/spike-d-report.json`
- `artifacts/phase0/spike-e-report.json`
- `spikes/NOVA.Spike.WinUI/AppPackages/NOVA.Spike.WinUI_1.0.0.0_x64_Test/` (MSIX)
- Local logs: `C:\Temp\opencode\phase0-verify1.log` and the final Phase 0 run log

## Conclusion

All Phase 0 spikes (A-E), legacy baseline audit, architecture tests, CI pipeline
definition, pack integrity verification and ADRs/decision updates are recorded with
measured evidence. Phase 0 exit gate is met subject to the limitations above, which
are carried into F08/F27/F29/F01 plans rather than hidden.
