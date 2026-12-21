# ADR-0003 - WinUI 3, MSIX packaging and Windows support matrix

Date: 2026-12-20
Status: Accepted for the Phase 0 build/package baseline and support matrix.
Related: `docs/DECISION_REGISTER.md` items 1, 4 and 5,
`docs/adr/ADR-0001-nova-target-framework.md`, `docs/RELEASE_AND_PACKAGING.md`,
`docs/PHASE_0_BASELINE_REPORT.md`.

## Context

The planning baseline selected WinUI 3 as the preferred GUI framework subject to
build/toolchain validation and left the exact Windows support matrix, minimum
Windows 10 edition/build and MSIX packaging viability open. Decision-register item 4
asks whether MSIX can package the chosen runtime strategy cleanly.

## Evidence (measured 2026-12-20, Windows 10.0.26300 x64)

Project: `spikes/NOVA.Spike.WinUI/NOVA.Spike.WinUI.csproj`

- `TargetFramework`: `net10.0-windows10.0.19041.0`; manifest `MinVersion` and
  `TargetPlatformMinVersion`: `10.0.17763.0`.
- Packages: `Microsoft.WindowsAppSDK` `2.7.2`, `Microsoft.Windows.SDK.BuildTools`
  `10.0.28000.3231`; `WindowsPackageType=None` + `WindowsAppSDKSelfContained=true`
  for the unpackaged local build.
- `dotnet build ... -c Release` succeeded: **0 warnings, 0 errors**.
- Local Release executable ran as a real WinUI 3 window, loaded its XAML and
  code-behind, wrote the `window-loaded` marker via `NOVA_SPIKE_MARKER`, auto-closed
  after 700 ms and exited with code **0**. The probe button declares
  `AutomationProperties.Name` so a future UI automation check can target it.
- `dotnet publish ... -c Release -r win-x64 -p:WindowsPackageType=MSIX
  -p:WindowsAppSDKSelfContained=true -p:GenerateAppxPackageOnBuild=true
  -p:AppxPackageSigningEnabled=false` produced
  `spikes/NOVA.Spike.WinUI/AppPackages/NOVA.Spike.WinUI_1.0.0.0_x64_Test/NOVA.Spike.WinUI_1.0.0.0_x64.msix`
  (**60,152,432 bytes**, unsigned development package).
- Toolchain used by the verified pipeline: .NET SDK 10.0.405 and 8.0.424, MSBuild
  from the .NET SDK, restored NuGet packaging/build tools. No Visual Studio IDE or
  Workload was required by this build. The machine also has Visual Studio Community
  2026 and Windows SDK 10.0.26100.0 installed, but they were not invoked by the
  documented commands.
- Publish emitted one non-fatal WinApp SDK warning: `mspdbcmf.exe` was not found, so
  no symbols package was generated. The MSIX itself was produced.
- WinApp CLI (`winget install Microsoft.winappcli`) was unavailable on this machine
  (`winget` could not find the package), so the workflow was proven with the .NET
  CLI equivalent; the optional VS Code launch configuration remains unverified.
- Portability was not exhaustively tested: only Windows build 10.0.26300 x64 ran the
  app and package. Windows 10 builds, ARM64, x86 and clean-VM install/upgrade were
  not executed.

## Decision

### Decision 1 - Framework, target and build workflow

- Use **WinUI 3 via Microsoft.WindowsAppSDK 2.7.2** for the desktop presentation
  layer, targeting **`net10.0-windows10.0.19041.0`** with C# 14, nullable enabled and
  warnings as errors. CIE remains on `net8.0`; NOVA libraries/tests remain on
  `net10.0` per ADR-0001.
- The verified workflow is **dotnet CLI first** (`dotnet restore/build/publish`,
  `dotnet run` or the produced executable, `dotnet test`). Visual Studio is optional;
  if used, it needs Windows App SDK/Windows SDK build tools matching the NuGet
  packages. `WindowsPackageType=None` is used for unpackaged local development;
  packaging uses an explicit `WindowsPackageType=MSIX` publish.
- **Validated support matrix for Phase 0:** Windows x64, OS build `10.0.26300`
  (development host), .NET SDK 10.0.405 (plus SDK 8.0.x to build/test CIE).
  Windows 10 editions/builds, Windows 11 builds other than 26300, x86 and ARM64 are
  **not validated** and are not claimed as supported.
- WinUI 3 project files are validated only in the spike at `spikes/NOVA.Spike.WinUI/`;
  this ADR does not approve any particular application project layout or create the
  production app.

### Decision 5 - Minimum Windows version and edition

- NOVA will **not promise Windows 10 support** in the planning baseline. The manifest
  floor `10.0.17763.0` is package metadata, not a tested support commitment.
- The only tested configuration is **Windows x64 build 10.0.26300, Core/Home-class
  edition**. A broader matrix (Windows 11 releases, Windows 10 if desired, ARM64)
  must be validated on real/VM machines before F29 publishes a support statement.

### Decision 4 - MSIX and PowerShell runtime packaging

- MSIX is viable as the primary package format for the WinUI 3 app: a
  self-contained Windows App SDK app packaged cleanly with the .NET CLI.
- Packaging the chosen **out-of-process PowerShell worker runtime and reviewed modules
  inside the MSIX is not yet end-to-end proven** by Spike B. Spike A proved the worker
  protocol with an external pinned `pwsh` 7.6.11; the MSIX spike did not bundle or
  launch that worker. The accepted strategy is: package worker scripts/modules as
  integrity-verified app assets and carry the pinned PowerShell 7.6.11 runtime as a
  bundled or explicitly checked prerequisite. **F29 must prove packaged worker
  launch, clean-VM install/upgrade/uninstall, signing and update recovery before
  publishing a release.** This is a packaging follow-up, not an open critical
  security design issue.

## Consequences

- Phase 0 has a reproducible, measured WinUI 3 build/launch/MSIX proof and a concrete
  Windows support matrix limited to what was actually tested.
- F29 owns: code signing, symbol packaging prerequisites (`mspdbcmf.exe`), clean-VM
  installation and recovery tests, and packaged PowerShell runtime validation.
- No claim of a runnable NOVA desktop application is made; the spike is throwaway
  validation code and production shell work belongs to Phase 1/F01.
- Decisions 1, 4 and 5 in `docs/DECISION_REGISTER.md` are resolved or narrowed with
  the F29 follow-up recorded above.

## Preflight app scaffold addendum (2026-12-21)

Commit `fce56bd` added a root-level WinUI template scaffold that did not build
(`dotnet build NOVA.csproj -c Debug` reported 1281 errors from repo-wide default
globbing, used the mismatched TFM `net10.0-windows10.0.26100.0`, and carried a
placeholder manifest identity plus an unapproved `systemAIModels` capability). Before
Phase 1 started, the scaffold was repaired into `src/NOVA.App/NOVA.App.csproj` and added
to `NOVA.sln` under `src`:

- TFM `net10.0-windows10.0.19041.0`, `TargetPlatformMinVersion` `10.0.17763.0`, x64 /
  `win-x64`, `Microsoft.WindowsAppSDK` `2.7.2`, `Microsoft.Windows.SDK.BuildTools`
  `10.0.28000.3231`, `WindowsPackageType=None` + `WindowsAppSDKSelfContained=true` for
  local development, `GenerateDocumentationFile=false`, nullable enabled, warnings as
  errors and C# 14. No WinApp CLI package dependency.
- `src/NOVA.App/Package.appxmanifest`: development identity `NOVA.Desktop` /
  `CN=NOVA Development`; `Windows.Desktop` target with `MinVersion` `10.0.17763.0` and
  `MaxVersionTested` `10.0.26300.0`; only `runFullTrust`. Removed `systemAIModels`,
  phone identity and the `Windows.Universal` target.
- Tooling: the .NET CLI remains the documented workflow; `.vscode` uses a C# build task
  and unpackaged `coreclr` launch instead of the unavailable `winapp` launch type;
  `AGENTS.md` records `winapp` as optional/unverified. `eng/verify-phase0.ps1` and CI
  now also build and MSIX-publish `src/NOVA.App`.
- Verified (2026-12-21, Windows `10.0.26300` x64): `dotnet build NOVA.sln` Debug and
  Release succeeded with 0 errors and 0 NOVA-owned warnings; `dotnet test NOVA.sln -c
  Release` passed 92 tests; local Release `NOVA.exe` and `dotnet run` launch wrote
  `window-loaded` and exited 0; MSIX publish produced unsigned
  `NOVA.App_1.0.0.0_x64.msix` (60,226,900 bytes) with the same non-fatal `mspdbcmf.exe`
  symbol-package warning as Spike B.

This remains a preflight shell scaffold, not F01 delivery: navigation, routes, view
models, shell tests and accessibility acceptance remain Phase 1/F01 work. Packaging,
signing and clean-VM validation remain F29.
