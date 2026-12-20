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

## Open decisions requiring evidence
1. Exact .NET target and WinUI 3 Windows support matrix.
2. In-process PowerShell SDK/runspaces versus out-of-process worker.
3. PowerShell version and module compatibility target.
4. Whether MSIX can package the chosen PowerShell runtime strategy cleanly.
5. Minimum Windows 10 edition/build, if any support is retained.
6. Plugin isolation boundary and trust model.
7. Voice provider and offline speech quality.
8. Whether CLI ships with consumer build or remains developer tool.

## Evidence log (non-binding until an ADR is accepted)
- 2026-12-20 — Decision 1 (.NET target): CIE builds on `net8.0` with SDK 8.0.424 and all 191 tests pass. The same machine also has SDK 10.0.405 and runtime 10.0.16 installed, so the CIE drop's statement that .NET 10 is unavailable does not hold here. Moving CIE/NOVA to `net10.0` remains a proposal until an ADR records the WinUI 3 / Windows App SDK compatibility check. See `plans/F03_cie_baseline_audit.md` §6–§8.
- 2026-12-20 — Repository setup (not a register decision): git initialized at the NOVA root; the CIE drop is vendored in-tree at `CIE/` (not a submodule). Recorded so that a later switch to submodule/subtree is a conscious change.

## Decision process
Create an ADR for material changes. Include context, options, evidence, security impact, compatibility, decision, and consequences. Do not treat a proposed technology as approved until tested.
