# F03 — CIE Baseline Audit (Discovery Artifact)

Date: 2026-12-20 | Status: discovery complete; adapter not implemented
Feature spec: `docs/features/F03_cie_language_engine_integration.md`
Plan: `plans/F03_cie_language_engine_integration_implementation_plan.md`
CIE integration spec: `docs/CIE_INTEGRATION.md`

This artifact records the first step of the F03 plan ("Discovery: inspect repository
state, current APIs, OS support and dependencies. Record deviations before coding")
and the "Required audit before integration" checklist in `docs/CIE_INTEGRATION.md`.
It records **verified** facts only; anything not exercised is listed as unverified.

## 1. Environment and repository state

| Item | Verified value |
|---|---|
| Repo | git initialized at NOVA root on 2026-12-20, branch `main`, baseline commit `9648b2d` |
| Working tree | clean at audit time |
| OS | Windows, `OS Version 10.0.26300`, RID `win-x64` |
| .NET SDKs | `8.0.424`, `10.0.405` |
| .NET runtimes | `Microsoft.NETCore.App` 8.0.30, 9.0.8, 10.0.16; `Microsoft.WindowsDesktop.App` 8.0.30, 9.0.8, 10.0.16 |
| CIE location | `CIE/` (vendored in the NOVA repo, not a submodule) |
| CIE git history | none of its own (`CIE/.gitignore` is present and applies inside the NOVA repo) |
| Legacy | `_LEGACY/Bot.bat` (12,483 bytes), `_LEGACY/Bot2.bat` (35,478 bytes) — **not audited** |

Note on the stray root file `#NOTE CIE MEANS CUSTOM INTENT ENGINE` (0 bytes): it was
committed with the baseline as found and is not referenced by any project.

## 2. What CIE is (as built, not as documented)

- `CIE.sln`: 12 src projects (`CIE.Contracts`, `CIE.Core`, 10 module libraries,
  `CIE.Cli`), 14 test projects, `samples/CIE.Sample.Host`, `benchmarks/CIE.Benchmarks`,
  `tools/CIE.TestRunner`.
- Target framework and language (centralized in `Directory.Build.props`):
  `net8.0`, `LangVersion 12`, `Nullable enable`, `ImplicitUsings enable`,
  `InvariantGlobalization true`, `TreatWarningsAsErrors false`, `Deterministic true`.
- Packages (centralized in `Directory.Packages.props`): `Microsoft.NET.Test.Sdk 17.11.1`,
  `xunit 2.9.2`, `xunit.runner.visualstudio 2.8.2`, `BenchmarkDotNet 0.14.0`.
- `global.json`: pins SDK `8.0.100` with `rollForward: latestFeature`.
- `CIE.Contracts` has no project references (verified in `CIE.Contracts.csproj`);
  `CIE.Core` references every other library.
- No Windows-specific TFM, no P/Invoke, no `Windows` package references.

## 3. Baseline build and test evidence

Commands run from `CIE/`:

```
dotnet build CIE.sln -v m     -> Build succeeded. 0 Error(s), 8 Warning(s), ~8 s
dotnet test CIE.sln --no-build -v q
```

Per-project results (all ran on `net8.0`, 0 failed, 0 skipped):

| Test project | Passed |
|---|---:|
| CIE.Text.Tests | 11 |
| CIE.Classification.Tests | 12 |
| CIE.Dialogue.Tests | 3 |
| CIE.Concurrency.Tests | 4 |
| CIE.Learning.Tests | 10 |
| CIE.Entities.Tests | 14 |
| CIE.Core.Tests | 14 |
| CIE.Integration.Tests | 35 |
| CIE.Intents.Tests | 16 |
| CIE.Understanding.Tests | 7 |
| CIE.Regression.Tests | 31 |
| CIE.Planning.Tests | 15 |
| CIE.Vocabulary.Tests | 9 |
| CIE.Storage.Tests | 10 |
| **Total** | **191** |

`dotnet test` works on this machine. The reflection runner `tools/CIE.TestRunner` and
the `DOTNET_CLI_HOME`/`DOTNET_EnableWriteXorExecute` workarounds described in
`CIE/AGENTS.md` are only needed in the Alpine/musl sandbox where that file was written
and are not required here.

Build warnings (8): 4 duplicate-`using` CS0105 and 1 possible null dereference CS8602 in
`src/CIE.Core/Engine/IntentEngine.cs` (line 240, `turn?.Confidence.Score`), 1 CS0105 in
`tests/CIE.Planning.Tests/PlanningTests.cs`, xUnit analyzer hints xUnit2031
(`IntentDefinitionTests.cs:40`) and xUnit2013 (`JsonLearningRepositoryTests.cs:47`).

CLI smoke test (piped through `cmd /c`):

```
open an application  -> NeedsClarification, intent application.open, confidence High
                        ask: Which application should I open?
notepad              -> ReadyForPlanning, slots application=notepad,
                        plan plan(application.open) [Ready]: application.launch
:new                 -> session reset
do not open notepad  -> Rejected, "utterance negates this intent",
                        "Understood: no action will be taken."
```

Header reports 9 built-in intents (demo domain) and profile `default`.

## 4. Audit checklist from `docs/CIE_INTEGRATION.md`

| # | Checklist item | Result |
|---|---|---|
| 1 | Inspect actual source, project targets, package references, tests | Done — §2, §3 |
| 2 | Verify public API against compiled implementation | Done — §5.1 |
| 3 | Does CIE target .NET 8 / upgrade path | Yes, `net8.0`; single switch in `Directory.Build.props` + `global.json`. .NET 10 is installable **on this machine** — see §6 |
| 4 | Session isolation and concurrency tests | Done — §5.2 |
| 5 | JSON configuration loading and all-or-nothing behaviour | Done — §5.4 |
| 6 | Learning states Suggested/Observed/Approved/Rejected | Done — §5.5 |
| 7 | Pattern grammar and entity validation | Done — §5.6 |
| 8 | Baseline build/test on the actual dev machine | Done — §3 |

### 5.1 Public API (verified in source)

`IIntentEngine` (`src/CIE.Contracts/Engine/IIntentEngine.cs`) exposes `Options`,
`Intents`, `EntityTypes`, `Learning`, `Diagnostics`, `CreateSession()`,
`CreateSession(string sessionId)`, two `Interpret` overloads (with and without
`CancellationToken`), `RegisterIntent`, `RegisterEntityType`, `AddSynonyms`.

`InterpretationOutcome` has exactly the six documented values: `Unknown`, `Recognized`,
`NeedsClarification`, `NeedsDisambiguation`, `ReadyForPlanning`, `Rejected`.

`InterpretationResult` carries `Input`, `NormalizedText`, `Outcome`, `IntentId`,
`IntentName`, `Score`, `Confidence`, `Candidates`, `Slots`, `Entities`, `Language`,
`Turn`, `Plan`, `Explanation`, `Diagnostics`.

`IConversationSession` owns all dialogue state (`State`, `History`, `Variables`,
`HasPendingQuestion`, `Reset`, `Cancel`); the engine holds no conversation state.

`ActionPlan` is data only (produced by `CIE.Planning`).

### 5.2 Absence of OS execution

Grep across `CIE/src` for `System.Diagnostics`, `Process.Start`, `DllImport`,
`HttpClient`, `WebClient`, `File.Delete/Move/Copy` found exactly one file with OS side
effects: `src/CIE.Storage/Json/JsonLearningRepository.cs`
(`Directory.CreateDirectory`, write `.tmp`, atomic `File.Move(overwrite: true)`).
That is host-directed learning persistence, not action execution. No process launch,
no networking, no P/Invoke, no registry access.

Consequence for F03: NOVA must treat the learning repository path as host-owned
configuration and point it at a NOVA-controlled data directory; default persistence in
the CIE CLI writes `cie-learning.json` in the working directory.

### 5.3 Session isolation and concurrency tests

- `CIE.Concurrency.Tests/ConcurrencyTests.cs`: 64 parallel sessions on one engine
  (`Many_sessions_interpret_concurrently_without_interference`); pending questions
  never leak between sessions; 8 parallel sessions each keep their own 2-turn history;
  a session created by engine A throws `ArgumentException` when passed to engine B.
- `CIE.Dialogue.Tests/SessionIsolationTests.cs`: 3 tests (independent pending
  questions, independent history, concurrent sessions).
- `CIE.Integration.Tests`: `Cancellation_resets_the_conversation`,
  `Cancellation_token_is_respected`, `Session_from_another_engine_is_rejected`,
  malformed/long/null input never throws.

### 5.4 Configuration loading

`CIE.Core/Configuration/EngineConfigurationExtensions.cs` provides
`LoadConfigurationFile` / configuration loading over `IIntentEngine` (extension
methods, not interface members). `CIE.Core.Tests/DeclarativeConfigurationTests.cs`
covers valid load, real recognition from loaded intents, loaded prompts, duplicate and
missing ids, unparsable patterns, unknown slot type warning, future schema version
rejected, invalid JSON reported not thrown, and
`Loading_over_an_existing_intent_id_fails_without_partial_registration`
(all-or-nothing). Loader validation defect: `Unknown_slot_type_warns_and_falls_back_to_text`
is an explicit fallback, not a hard failure.

### 5.5 Learning states

`CIE.Learning/Review/LearningStore.cs` implements `Suggested` → `Observed` (after 3
observations per `CIE/AGENTS.md`) → `Approved` (explicit) / `Rejected`; only `Approved`
influences recognition. `CIE.Learning.Tests` = 10 tests. Storage schema version is 2;
unknown/future versions and invalid JSON are rejected (`CIE.Storage.Tests`).

### 5.6 Pattern grammar and entity validation

Patterns are ordered parts (words, `[optional]`, `(a|b)`, `{slot:SlotType}`) with
filler-skipping between parts, no bag-of-words reordering
(`Patterns_are_predictable_not_bag_of_words`). Typed slots validate and normalize
(`"075"` → `"75"`; text rejected by a number slot); placeholders such as
"application" are refused as slot values. Covered by `CIE.Intents.Tests` (16),
`CIE.Entities.Tests` (14), `CIE.Planning.Tests` (15).

## 6. Deviations between CIE docs and reality (doc-drift register)

| ID | Where | Claim | Actual |
|---|---|---|---|
| D1 | `CIE/README.md` | Engine reachable through "two contracts"; `engine.LoadConfigurationFile(...)` shown in quick example | `LoadConfigurationFile` is an extension in `CIE.Core`, not on `IIntentEngine`. A NOVA adapter must reference `CIE.Core` (or re-implement config loading) to use JSON intent config. |
| D2 | `CIE/README.md` API listing | Omits `CreateSession(string)`, `EntityTypes`, and `IConversationSession` members | Present in compiled contract |
| D3 | `CIE/AGENTS.md` | "13 test projects" | **14** test projects (191 tests) |
| D4 | `CIE/README.md` | "40 concurrent sessions are covered by a test" | Test uses **64** sessions |
| D5 | `CIE/AGENTS.md`, `CIE/Directory.Build.props`, `CIE/CHANGELOG.md` | .NET 10 LTS "not installable in this sandbox" | True only of that sandbox. Here SDK 10.0.405 and runtime 10.0.16 are installed. The net8.0/C#12 baseline is now a choice, not a constraint. |
| D6 | Source | `IntentEngine.cs:240` CS8602 possible null dereference on `turn?.Confidence.Score` | Compiler warning; `DialogueTurn.Confidence` is nullable. Low-severity hardening item for upstream CIE; not fixed here (do not fork CIE as first step). |

## 7. Implications for the F03 adapter (not yet designed/approved)

1. **Assembly references:** NOVA.Language adapter → `CIE.Contracts` (engine interface,
   results) **and** `CIE.Core` (engine construction + JSON config extension methods).
   Avoid referencing the individual module libraries unless needed.
2. **Outcome mapping:** six CIE outcomes map 1:1 to NOVA `InterpretationEnvelope`
   outcomes plus `Plan` as a *proposal* only; NOVA's registry/validator must treat
   `ActionPlan` steps as unverified intent declarations (capability ID, parameters).
3. **Session mapping:** one `IConversationSession` per NOVA conversation; session
   identity must be owned by NOVA; never share across conversations.
4. **Persistence:** disable/relocate CIE's JSON learning file to the NOVA data
   directory; learning is already gated on explicit `Approve`.
5. **Threading:** `Interpret` is synchronous; the adapter must honour the
   `CancellationToken` overload and avoid holding NOVA locks while calling CIE.
6. **Target framework:** F03 must not pin net8.0 until the net10 decision (§8) is made,
   or must follow the same central switch as NOVA's solution.
7. **InvariantGlobalization:** CIE sets it true. If NOVA wants culture-aware formatting
   it must keep that boundary in mind when referencing CIE projects.

## 8. Decision register impact

- Open decision 1 (exact .NET target / WinUI 3 matrix): new evidence — CIE passes all
  191 tests on net8.0 with SDK 8.0.424; .NET 10 SDK/runtime are present on this machine.
  **Migration to net10.0 remains a proposal** pending an ADR; WinUI 3 / Windows App SDK
  compatibility with net10.0 is untested.
- Open decision 2 (PowerShell runspace vs. out-of-process): not touched by this audit.
- Repository decision (not in the register): git initialized at NOVA root with CIE
  vendored in-tree. If CIE is to track an upstream repository, convert to a submodule
  or subtree before adapter work begins.

## 9. Not verified / limitations

- No WinUI 3 / Windows App SDK build was attempted; no UI project exists yet.
- No net10.0 build of CIE was attempted; this audit only establishes that the SDK is
  installed.
- The legacy batch files were not read for behaviour beyond their sizes.
- Environment anomaly observed while running the CLI smoke test, recorded for follow-up
  and **not attributed to NOVA/CIE**: `HKCU\Software\Microsoft\Command Processor\AutoRun`
  is set to `"C:\Users\Atawaji Nathaniel\AppData\Roaming\MediaRuntime\RuntimeHost.exe"`,
  and that executable does not exist (every `cmd` invocation prints two errors).
  `AppData\Roaming\MediaRuntime\` was created 2026-12-20 and contains only MinGW DLLs
  (`libgcc_s_seh-1`, `libhwloc-15`, `libltdl-7`, `libuv-1`, `libwinpthread-1`).
  A second `HKCU\...\Run` value `CloudSyncSvc` points at
  `AppData\Roaming\CloudSyncData\cloudsynchost.exe`, and that folder is empty.
  Nothing was executed to investigate. Owner to verify provenance.

## 10. F03 exit gate status (historical discovery snapshot)

> Phase 0 closure update (2026-12-20): this section records the discovery state before
> adapter code existed. ADR-0001 settled the target framework, and the adapter slice,
> 57 language tests and Phase 0 Spike C harness are now delivered (see
> `plans/F03_cie_language_engine_integration_implementation_plan.md`). F03 remains
> **In progress** for UI/CLI exposure, a live disambiguation case and hardening.

| Item | Status |
|---|---|
| Discovery (this audit) | Complete |
| Contracts (NOVA request/result DTOs, mapping) | Not started |
| Adapter implementation | Not started |
| Integration test: text → CIE → typed interpretation with no OS action until NOVA pipeline invoked | Not started |
| Acceptance gate (`NOVA receives structured interpretations while CIE remains unable to execute OS actions`) | **Not yet met** — no adapter code exists |
