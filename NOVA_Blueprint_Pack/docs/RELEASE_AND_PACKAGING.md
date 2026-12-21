# Release, Packaging and Updates

Evaluate MSIX as the primary Windows distribution format, including Windows App SDK dependencies, PowerShell runtime requirements, module asset deployment, app identity and update channels. A portable/developer build may exist for internal testing.

Release pipeline: restore pinned dependencies; build Release; run unit/integration/security tests; run PowerShell static analysis and Pester; verify script/module hashes; package; sign; install in clean test VM; smoke test; produce release notes and rollback plan.

Do not promise Windows 10 support until the exact OS edition/build and dependency matrix has been validated. Publish a support matrix and minimum PowerShell version. Updates must preserve user data and support recovery after interrupted installation.

## Phase 0 packaging baseline (2026-12-20)
`docs/adr/ADR-0003-winui-packaging-windows-matrix.md` records the Phase 0 Spike B evidence: WinUI 3 via `Microsoft.WindowsAppSDK 2.7.2` and `Microsoft.Windows.SDK.BuildTools 10.0.28000.3231` on `net10.0-windows10.0.19041.0`, validated with the .NET CLI (`dotnet build` Release 0 warnings/0 errors, local launch wrote the `window-loaded` marker and exited 0, and `dotnet publish` with `WindowsPackageType=MSIX` + `WindowsAppSDKSelfContained=true` produced an unsigned 60,152,432-byte MSIX).

- Validated matrix is **Windows x64 build 10.0.26300 only**. The manifest `MinVersion`/`TargetPlatformMinVersion` `10.0.17763.0` is metadata, not a tested support commitment; Windows 10 support is not promised.
- The `winapp` CLI was unavailable on this host (`winget` could not find it), so the optional VS Code launch configuration was not exercised; the dotnet CLI workflow is the proven path.
- MSIX packaging of the selected out-of-process PowerShell worker runtime is **not yet end-to-end proven**. Spike A proved the worker protocol with an external pinned `pwsh` 7.6.11; Spike B did not bundle or launch it from the package.
- F29 must validate packaged worker launch, code signing, symbol packaging prerequisites (`mspdbcmf.exe` was missing, so no symbols package was produced), clean-VM install/upgrade/uninstall, interrupted-update recovery and any broader OS/architecture support claims before a release is published.
- `.github/workflows/ci.yml` runs the same local pipeline as `eng/verify-phase0.ps1`, but hosted GitHub Actions has not executed because the repository has no remote.

## Preflight app scaffold (2026-12-21)
`src/NOVA.App/NOVA.App.csproj` is the repaired WinUI 3 shell scaffold (from `fce56bd`) and is included in `NOVA.sln`, `eng/verify-phase0.ps1` and CI. It uses the ADR-0003 baseline (`Microsoft.WindowsAppSDK 2.7.2`, `net10.0-windows10.0.19041.0`, self-contained Windows App SDK), builds unpackaged locally, launches with `NOVA_APP_MARKER`/`NOVA_APP_AUTOCLOSE_MS` smoke hooks, and publishes an unsigned development MSIX. `Package.appxmanifest` uses development identity `NOVA.Desktop` / `CN=NOVA Development`, `Windows.Desktop` `MinVersion 10.0.17763.0` / `MaxVersionTested 10.0.26300.0`, and only `runFullTrust` (no `systemAIModels`). This is preflight scaffolding only: F01 remains Not started, and signing/clean-VM/packaged-worker validation remains F29.
