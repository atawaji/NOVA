# ADR-0001 — Target framework for NOVA-owned projects

Date: 2026-12-20
Status: Accepted for NOVA-owned libraries and tests. The WinUI 3 / Windows App SDK
compatibility part of decision-register item 1 is now evidenced and resolved by
`docs/adr/ADR-0003-winui-packaging-windows-matrix.md` (Phase 0 Spike B).
Supersedes: nothing. Related: `plans/F03_cie_baseline_audit.md`, `docs/DECISION_REGISTER.md` item 1,
`docs/adr/ADR-0003-winui-packaging-windows-matrix.md`.

## Context

The blueprint left decision-register item 1 ("Exact .NET target and WinUI 3 Windows
support matrix") open until tested. The vendored CIE drop targets `net8.0` / C# 12 and
its docs assumed .NET 10 was not installable — an assumption that was only true of the
sandbox where CIE was reworked, not of this development machine.

## Evidence (measured on 2026-12-20, Windows 10.0.26300, `win-x64`)

- Installed SDKs: `8.0.424` and `10.0.405`; runtimes `8.0.30`, `9.0.8`, `10.0.16`
  (`Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App`).
- A root `global.json` pinning `10.0.100` with `rollForward: latestFeature` resolves
  to SDK `10.0.405`; `CIE/` keeps its own `global.json` and still resolves SDK `8.0.424`.
- SDK 10 builds the untouched `CIE/CIE.sln` (`net8.0` projects): 0 errors, 8 pre-existing
  warnings. CIE tests: 14 projects, 191 passed, 0 failed.
- `NOVA.sln` (`src/NOVA.Contracts`, `src/NOVA.Language`, `tests/NOVA.Language.Tests`)
  targets `net10.0` / C# 14 and references the `net8.0` CIE libraries as project
  references. Debug and Release builds succeed with 0 warnings in NOVA-owned projects
  (warnings-as-errors and XML docs enabled). `NOVA.Language.Tests`: **57 passed, 0 failed**
  on the .NET 10 test host.

## Decision

1. NOVA-owned projects (`src/`, `tests/`) target **`net10.0`** with `LangVersion 14`,
   nullable enabled, warnings treated as errors, XML documentation required, and
   centralized package versions. The shared settings live in the root
   `Directory.Build.props`, `Directory.Packages.props` and `global.json`.
2. CIE remains **unchanged at `net8.0`**. NOVA consumes it as project references. Moving
   CIE itself to a newer TFM stays a separate, evidence-backed change (its own docs say
   it is a one-line switch plus a green `tools/release-check.sh`).
3. This ADR does not approve a WinUI 3 / Windows App SDK target. That gate belongs to
   Phase 0 Spike B (`plans/PHASE_0_TECHNICAL_SPIKES.md`) and must be confirmed on this
   machine before any WinUI project is created. If WinUI 3 cannot target `net10.0`, a
   new ADR supersedes this one for the presentation project or for the solution.

## Consequences

- NOVA libraries build and test on a currently supported LTS runtime (the .NET 8 LTS
  support window ended in November 2026), while CIE stays on its validated baseline.
- A `net10.0` test project consumes the `net8.0` CIE libraries without retargeting them.
- `NOVA.sln` includes the CIE library projects pulled in through project references;
  their pre-existing compiler warnings (tracked in `plans/F03_cie_baseline_audit.md` §3)
  are visible in solution builds but are not introduced by NOVA.
- No self-contained/trimming/AOT or packaging implications have been evaluated yet;
  these belong to F29 and Spike B.
- If the WinUI check fails, the fallback is to retarget NOVA projects to a TFM the
  chosen Windows App SDK supports; that is a `Directory.Build.props` + `global.json`
  change plus a re-run of the suites.
- Phase 0 update (2026-12-20): the WinUI check passed on Windows build 10.0.26300 x64
  (Spike B Release build, local launch and self-contained MSIX package). ADR-0003
  records the WinUI target, packaging baseline and validated support matrix (limited
  to Windows x64 build 10.0.26300; Windows 10 not yet claimed). The fallback above was
  not needed.
