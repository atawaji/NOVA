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

## Decision process
Create an ADR for material changes. Include context, options, evidence, security impact, compatibility, decision, and consequences. Do not treat a proposed technology as approved until tested.
