# NOVA

Native Windows assistant and automation environment with a deliberately hybrid
runtime: **C#/.NET owns the durable application, contracts, state, orchestration and
safety boundaries; PowerShell is a first-class automation plane**, reached only through
the NOVA PowerShell host once that component exists.

## Status

Planning baseline plus the first F03 slice (language contracts and the CIE adapter).
There is no desktop app or executable yet. Live phase milestones, feature status and
debugging gates are tracked in [`PROGRESS.md`](PROGRESS.md).

## Repository layout

| Path | Purpose |
|---|---|
| `PROGRESS.md` | Living build tracker: phase milestones, feature status, gates, debugging milestones and evidence log. |
| `NOVA_Blueprint_Pack/` | Planning pack (product, architecture, security, 30 feature specs and plans). Start at its `README.md`. |
| `CIE/` | Vendored Custom Intent Engine — deterministic NLU, returns declarative plans only, never executes. Kept unchanged on `net8.0`. |
| `src/NOVA.Contracts/` | Shared contracts; `Language/` holds `ILanguageService`, `InterpretationEnvelope` and friends. References no engine assembly. |
| `src/NOVA.Language/` | CIE adapter implementing `ILanguageService` (`CieLanguageService`, `InterpretationMapper`). |
| `tests/NOVA.Language.Tests/` | Contract, integration, failure, concurrency and architecture tests. |
| `_LEGACY/` | Legacy batch scripts (`Bot.bat`, `Bot2.bat`), audited statically (never executed); see `NOVA_Blueprint_Pack/docs/LEGACY_BEHAVIOR_MAP.md`. |

Key decisions live in `NOVA_Blueprint_Pack/docs/adr/`; the F03 baseline audit is
`NOVA_Blueprint_Pack/plans/F03_cie_baseline_audit.md` and the legacy audit is
`NOVA_Blueprint_Pack/docs/LEGACY_BEHAVIOR_MAP.md`.

## Build and test

Requirements: .NET SDK 10.0.x for NOVA (pinned by the root `global.json`) and .NET SDK
8.0.x for CIE's own solution (`CIE/global.json`).

```powershell
dotnet build NOVA.sln
dotnet test  NOVA.sln            # NOVA tests (net10.0), 57 at time of writing

dotnet test  CIE/CIE.sln         # CIE suite (net8.0), 191 tests; CIE's global.json selects SDK 8
```

## Rules of the road

- Read `PROGRESS.md` before every slice and update it before finishing; read
  `NOVA_Blueprint_Pack/agent/AI_BUILD_RULES.md` before changing code.
- Natural-language input is untrusted data. An interpretation or `PlanProposal` never
  authorises an action; only NOVA's capability registry and authorization pipeline can.
- Do not modify the CIE drop unless a change is separately justified; NOVA adapts to it.
- Every feature needs tests, updated docs and acceptance evidence before it is "done".
