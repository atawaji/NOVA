# Architecture Decision Register

## Accepted for planning baseline
- Windows-first native desktop assistant.
- C#/.NET is the host/control plane.
- PowerShell is a major first-class automation/Windows operations plane.
- WinUI 3 is the preferred GUI framework, subject to build/toolchain validation.
- Existing deterministic CIE is preserved and integrated via adapter.
- Modular monolith for initial product.
- SQLite local persistence.
- Offline-first core; no mandatory LLM or cloud account.
- Declarative plans separated from execution.

## Resolved decisions (Phase 0, 2026-12-20)
1. **WinUI 3 Windows support matrix** - resolved by `docs/adr/ADR-0001-nova-target-framework.md` and `docs/adr/ADR-0003-winui-packaging-windows-matrix.md`. NOVA libraries/tests target `net10.0`; CIE stays `net8.0`; WinUI 3 uses `Microsoft.WindowsAppSDK 2.7.2` on `net10.0-windows10.0.19041.0`. Validated matrix is Windows x64 build `10.0.26300` only (Spike B build, local launch, MSIX); other Windows builds/architectures are unvalidated.
2. **In-process PowerShell SDK/runspaces versus out-of-process worker** - resolved by `docs/adr/ADR-0002-powershell-host-runtime.md`. Out-of-process worker is the production default; in-process SDK is optional only for trusted host-internal low-latency cases, never untrusted modules.
3. **PowerShell version and module compatibility target** - resolved by `docs/adr/ADR-0002-powershell-host-runtime.md`. Target PowerShell `7.6.11` / `Microsoft.PowerShell.SDK` `7.6.11` (the `net10.0` line); 7.7.1 passed the spike worker but its SDK line targets `net11.0`, so moving requires a new ADR.
4. **Whether MSIX can package the chosen PowerShell runtime strategy cleanly** - resolved in principle by `docs/adr/ADR-0003-winui-packaging-windows-matrix.md`: MSIX packages a self-contained WinUI 3 app cleanly, and worker modules/scripts are to ship as integrity-verified assets with a pinned PowerShell 7.6.11 runtime bundled or checked as a prerequisite. End-to-end packaged worker launch, signing and clean-VM install/update remain required F29 validation.
5. **Minimum Windows 10 edition/build, if retained** - resolved by `docs/adr/ADR-0003-winui-packaging-windows-matrix.md`: Windows 10 support is not promised in the planning baseline. The manifest floor `10.0.17763.0` is metadata; the only validated platform is Windows x64 build `10.0.26300` (Core/Home-class). Broader matrix must be validated before F29 publishes support claims.

## Open decisions requiring evidence
6. Plugin isolation boundary and trust model.
7. Voice provider and offline speech quality.
8. Whether CLI ships with consumer build or remains developer tool.

## Evidence log (non-binding until an ADR is accepted)
- 2026-12-20 - Decision 1 (.NET target): CIE builds on `net8.0` with SDK 8.0.424 and all 191 tests pass. The same machine also has SDK 10.0.405 and runtime 10.0.16 installed, so the CIE drop's statement that .NET 10 is unavailable does not hold here. Moving CIE/NOVA to `net10.0` remained a proposal until ADR-0001. See `plans/F03_cie_baseline_audit.md` §6-§8.
- 2026-12-20 - Repository setup (not a register decision): git initialized at the NOVA root; the CIE drop is vendored in-tree at `CIE/` (not a submodule). Recorded so that a later switch to submodule/subtree is a conscious change.
- 2026-12-20 - Decision 1 (partial, accepted): ADR-0001 sets NOVA-owned projects to `net10.0` / C# 14, keeps CIE unchanged at `net8.0`, and records the WinUI 3 matrix as still open. Evidence: NOVA.sln builds clean on SDK 10.0.405; 57 NOVA tests and 191 CIE tests pass. See `docs/adr/ADR-0001-nova-target-framework.md`.
- 2026-12-20 - Decisions 2 and 3 (accepted): ADR-0002 selects out-of-process PowerShell worker as production default and PowerShell 7.6.11 target. Evidence: Spike A harness `spikes/NOVA.Spike.PowerShell/` on `pwsh` 7.6.11 (cold median 1,264.69 ms, warm median 1.796 ms, classified rejections, cancellation 295 ms with worker recycled, module hash check), in-process SDK 7.6.11 comparison (warm median 0.432 ms), Pester 11 passed, PSScriptAnalyzer 0 findings. See `docs/adr/ADR-0002-powershell-host-runtime.md` and `docs/PHASE_0_BASELINE_REPORT.md`.
- 2026-12-20 - Decisions 1, 4 and 5 (accepted/narrowed): ADR-0003 records WinUI 3 `Microsoft.WindowsAppSDK 2.7.2` on `net10.0-windows10.0.19041.0`, dotnet CLI build workflow, local Release launch exit 0, self-contained MSIX 60,152,432 bytes, validated Windows x64 build 10.0.26300 matrix only, no Windows 10 support promise, and F29 follow-up for packaged PowerShell worker/signing/clean-VM validation. See `docs/adr/ADR-0003-winui-packaging-windows-matrix.md`.
- 2026-12-20 - Persistence baseline (accepted): ADR-0004 records SQLite `Microsoft.Data.Sqlite 10.0.16` WAL/transactional migrations/parameterized repositories/verified backup/restore and fail-closed schema rejection, proven by Spike E harness and 18 tests, with F27 lifecycle locking/conflict preview/encryption follow-ups. See `docs/adr/ADR-0004-sqlite-persistence-baseline.md`.
- 2026-12-20 - Phase 0 full verification: `eng/verify-phase0.ps1` exited 0 (`PHASE 0 VERIFICATION PASS`): 92 NOVA tests, 191 CIE tests, Spike A-E PASS, Pester 11 passed, PSScriptAnalyzer 0 findings, pack hashes 0 mismatches. Local only; hosted CI not run because no remote is configured. See `docs/PHASE_0_BASELINE_REPORT.md` and `docs/PHASE_0_REVIEW.md`.
- 2026-12-21 - Preflight WinUI scaffold repair: `fce56bd` root template was moved/repaired to `src/NOVA.App` and added to `NOVA.sln`; TFM aligned to ADR-0003 `net10.0-windows10.0.19041.0`; manifest cleaned to development identity and `runFullTrust` only (`systemAIModels` removed); dotnet CLI tooling documented; `eng/verify-phase0.ps1` and CI now build/publish the app. Verified Debug/Release solution builds 0 errors/0 NOVA warnings, 92 NOVA tests pass, local launch wrote `window-loaded` and exited 0, unsigned MSIX 60,226,900 bytes produced. F01 remains Not started; see ADR-0003 addendum.

- 2026-12-24 - F08 PowerShell host implementation: `NOVA.PowerShell` implements the ADR-0002 out-of-process worker default with strict stdin/stdout JSON-line protocol, bounded worker pool/queue, timeout/cancellation/crash recycle, circuit breaker, host-side typed output validation, constrained environment/paths, static module policy + SHA-256 pins, defense-in-depth cmdlet overrides and privacy-safe audit; packaged `NovaHostProbe` assets verified. Worker uses FullLanguage (ConstrainedLanguage blocks required JSON/collection operations) and is not a sandbox; production capability binding remains F09, CLI/UI remains F22, and packaged-runtime/signing/clean-VM validation remains F29. Evidence: 48 new xUnit tests (317 NOVA total), 26 Pester tests, PSScriptAnalyzer 0 findings across 12 files, full verification PASS (see `plans/F08_powershell_automation_host_implementation_plan.md`).
## Decision process
Create an ADR for material changes. Include context, options, evidence, security impact, compatibility, decision, and consequences. Do not treat a proposed technology as approved until tested.
