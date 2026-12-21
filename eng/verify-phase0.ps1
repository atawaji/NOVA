<#
.SYNOPSIS
    Runs the full NOVA Phase 0 verification pipeline.
.DESCRIPTION
    Mirrors the GitHub Actions CI job: blueprint pack verification, Debug/Release
    solution builds, .NET and CIE tests, Spike A-E builds/harnesses, Pester and
    PSScriptAnalyzer. Exits non-zero on the first failing check.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$WorkerPwsh = $env:NOVA_PWSH
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$previousLocation = Get-Location
Set-Location -LiteralPath $RepoRoot
try {
    New-Item -ItemType Directory -Path (Join-Path $RepoRoot 'artifacts\phase0') -Force | Out-Null

    & (Join-Path $PSScriptRoot 'verify-pack.ps1') -RepoRoot $RepoRoot

    dotnet build NOVA.sln -c Debug --nologo
    dotnet build NOVA.sln -c Release --nologo
    dotnet test NOVA.sln -c Release --no-build --nologo

    # WinUI desktop shell preflight: explicit Release build and MSIX packaging.
    dotnet build src\NOVA.App\NOVA.App.csproj -c Release --nologo
    dotnet publish src\NOVA.App\NOVA.App.csproj -c Release -r win-x64 -p:WindowsPackageType=MSIX -p:WindowsAppSDKSelfContained=true -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false --nologo

    Push-Location -LiteralPath (Join-Path $RepoRoot 'CIE')
    try {
        dotnet test CIE.sln --nologo
    }
    finally {
        Pop-Location
    }

    # Spike A - PowerShell runtime comparison.
    dotnet build spikes\NOVA.Spike.PowerShell\NOVA.Spike.PowerShell.csproj -c Release --nologo
    $pwshPath = if ([string]::IsNullOrWhiteSpace($WorkerPwsh)) { (Get-Process -Id $PID).Path } else { $WorkerPwsh }
    dotnet spikes\NOVA.Spike.PowerShell\bin\Release\net10.0\NOVA.Spike.PowerShell.dll --pwsh $pwshPath --iterations 25 --report artifacts\phase0\spike-a-report.json

    # Spike B - WinUI 3 build and MSIX packaging (interactive launch is a separate local probe).
    dotnet build spikes\NOVA.Spike.WinUI\NOVA.Spike.WinUI.csproj -c Release --nologo
    dotnet publish spikes\NOVA.Spike.WinUI\NOVA.Spike.WinUI.csproj -c Release -r win-x64 -p:WindowsPackageType=MSIX -p:WindowsAppSDKSelfContained=true -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false --nologo

    # Spike C - CIE adapter console harness.
    dotnet build spikes\NOVA.Spike.CieHarness\NOVA.Spike.CieHarness.csproj -c Release --nologo
    dotnet spikes\NOVA.Spike.CieHarness\bin\Release\net10.0\NOVA.Spike.CieHarness.dll --report artifacts\phase0\spike-c-report.json

    # Spike D - capability boundary proof.
    dotnet build spikes\NOVA.Spike.CapabilityBoundary\NOVA.Spike.CapabilityBoundary.csproj -c Release --nologo
    dotnet spikes\NOVA.Spike.CapabilityBoundary\bin\Release\net10.0\NOVA.Spike.CapabilityBoundary.dll --report artifacts\phase0\spike-d-report.json

    # Spike E - SQLite persistence proof.
    dotnet build spikes\NOVA.Spike.Persistence\NOVA.Spike.Persistence.csproj -c Release --nologo
    dotnet spikes\NOVA.Spike.Persistence\bin\Release\net10.0\NOVA.Spike.Persistence.dll --report artifacts\phase0\spike-e-report.json

    Import-Module -Name Pester -MinimumVersion 6.3.0 -Force
    $pesterResult = Invoke-Pester -Path (Join-Path $RepoRoot 'tests\PowerShell') -Output Detailed -PassThru
    if ($pesterResult.FailedCount -gt 0) {
        throw "Pester reported $($pesterResult.FailedCount) failed test(s)."
    }

    & (Join-Path $PSScriptRoot 'check-powershell.ps1') -RepoRoot $RepoRoot

    Write-Output 'PHASE 0 VERIFICATION PASS'
}
finally {
    Set-Location -LiteralPath $previousLocation
}
