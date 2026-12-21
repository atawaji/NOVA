# Working on NOVA

NOVA is a WinUI 3 desktop app built with the
[Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/) on top of
a hybrid C#/.NET + PowerShell runtime. C# owns the control plane; PowerShell is reached
only through the approved NOVA PowerShell host protocol (see
`NOVA_Blueprint_Pack/agent/AI_BUILD_RULES.md`).

## Project layout

- `src/NOVA.App/` - WinUI 3 desktop shell (`net10.0-windows10.0.19041.0`, x64,
  unpackaged self-contained Windows App SDK for local development; explicit MSIX publish
  for packaging). Manifest: `src/NOVA.App/Package.appxmanifest`.
- `src/NOVA.Contracts/`, `src/NOVA.Language/` - control-plane contracts and CIE adapter.
- `CIE/` - vendored Custom Intent Engine (`net8.0`, unmodified; returns plans only).
- `spikes/` - Phase 0 validation code only; not production features.
- `tests/` - xUnit and Pester suites.
- `NOVA.sln` - includes the app, libraries, spikes and tests.

## Development workflow

1. Read `PROGRESS.md` and `NOVA_Blueprint_Pack/agent/AI_BUILD_RULES.md` first.
2. Build the solution and fix any errors or warnings:
   ```powershell
   dotnet build NOVA.sln -c Debug
   dotnet build NOVA.sln -c Release
   dotnet test  NOVA.sln -c Release --no-build
   ```
3. Run the desktop shell locally (unpackaged, self-contained):
   ```powershell
   dotnet run --project src\NOVA.App\NOVA.App.csproj -c Debug
   ```
   For automated launch checks, set `NOVA_APP_MARKER` to a file path (written with
   `window-loaded` after the window loads) and optionally `NOVA_APP_AUTOCLOSE_MS` to
   close the window after a delay.
4. Package the MSIX (unsigned development package):
   ```powershell
   dotnet publish src\NOVA.App\NOVA.App.csproj -c Release -r win-x64 `
     -p:WindowsPackageType=MSIX -p:WindowsAppSDKSelfContained=true `
     -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false
   ```
5. Run the full local verification pipeline before committing (pack hashes, Debug/Release
   builds, NOVA/CIE tests, Spikes A-E, app MSIX publish, Pester and PSScriptAnalyzer):
   ```powershell
   pwsh -NoLogo -NoProfile -File eng\verify-phase0.ps1 -WorkerPwsh <path-to-pwsh-7.6.11>\pwsh.exe
   ```
6. If any file under `NOVA_Blueprint_Pack/` changed, refresh `SHA256SUMS.txt` and
   `PACK_INDEX.md` and run `eng\verify-pack.ps1`.

## Optional WinApp CLI

The [WinApp CLI](https://github.com/microsoft/WinAppCli) is optional tooling. It is
available on the validated development host (0.8.0; `winapp ui` was used for the Phase 1
accessibility walkthrough) and its VS Code integration is unverified. The .NET CLI
workflow above remains the proven path for builds, tests and CI. If it is available on
your machine, use `winapp --help` / `winapp <command> --help` to discover commands. Do not
make builds or tests depend on it.
