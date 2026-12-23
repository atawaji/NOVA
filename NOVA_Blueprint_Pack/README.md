# NOVA — Blueprint & Implementation Pack

Version: 1.0-draft | Date: 2026-12-20 | Status: planning baseline

This pack defines the product, architecture, feature specifications, implementation plans, and operating rules for building NOVA. It is intended to remain in the repository and be consulted by coding agents throughout implementation.

## Product direction
NOVA is a native Windows assistant and automation environment with a deliberately hybrid runtime: **C#/.NET owns the durable application, contracts, UI, state, orchestration, and safety boundaries; PowerShell is a first-class automation and Windows-administration language**, used through constrained, versioned script modules and runspaces. Neither language is merely incidental. The design can add native Win32/Windows App SDK adapters where necessary.

## Pack map
- `docs/`: product requirements, architecture, contracts, security, UX, data and operational specifications.
- `plans/`: feature-by-feature delivery plans, dependencies, tests and acceptance criteria.
- `agent/`: mandatory instructions for AI coding agents and documentation maintenance.

## First read order
1. `agent/AI_BUILD_RULES.md`
2. `docs/PRODUCT_CHARTER.md`
3. `docs/HYBRID_ARCHITECTURE.md`
4. `docs/SECURITY_MODEL.md`
5. `docs/FEATURE_CATALOG.md`
6. `plans/MASTER_IMPLEMENTATION_ROADMAP.md`
7. Relevant feature plan before touching that feature.

## Non-negotiable constraints
- Windows-first; offline-first for core features.
- C# and PowerShell are both major technologies with explicit ownership boundaries.
- Existing Custom Intent Engine (CIE) is preserved and integrated through an adapter; do not replace it without a separately approved decision.
- Natural-language interpretation is separate from action execution.
- No arbitrary natural-language-to-shell execution.
- Every action is typed, validated, authorized, logged, cancellable, and verified.
- No feature is complete without tests, docs, and acceptance evidence.

## Important status note
This is a fresh planning baseline, not a claim that any feature has been implemented or that all legacy behaviour is safe. The supplied batch files and CIE archive were inspected at a high level to seed the feature catalogue. Exact command-by-command legacy migration remains an implementation-phase audit deliverable.

## Phase 0 verification record (2026-12-20)
Phase 0 technical validation is complete; see `docs/PHASE_0_BASELINE_REPORT.md`, `docs/PHASE_0_REVIEW.md`, `docs/DECISION_REGISTER.md` and ADRs `docs/adr/ADR-0001` through `ADR-0004`. The legacy batch audit is `docs/LEGACY_BEHAVIOR_MAP.md` and the CIE baseline audit is `plans/F03_cie_baseline_audit.md`. These records are spike/validation evidence only: at Phase 0 completion no production feature was marked complete (current implementation status and feature evidence are tracked in the repository-root `PROGRESS.md`), and packaging/clean-VM limits are carried into F29.
