<#
.SYNOPSIS
    Runs PSScriptAnalyzer over NOVA-owned PowerShell scripts.
.DESCRIPTION
    Scans eng/, spikes/, tests/ and src/NOVA.PowerShell/ recursively for
    PowerShell files while excluding generated bin/ and obj/ output. Exits
    non-zero when any analyzer finding is reported.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'

$roots = @('eng', 'spikes', 'tests', 'src\NOVA.PowerShell') | ForEach-Object { Join-Path $RepoRoot $_ }
$files = @(
    foreach ($root in $roots) {
        if (Test-Path -LiteralPath $root -PathType Container) {
            Get-ChildItem -LiteralPath $root -Recurse -File | Where-Object {
                $_.Extension -in '.ps1', '.psm1', '.psd1' -and $_.FullName -notmatch '\\(bin|obj|AppPackages)\\'
            }
        }
    }
)

if ($files.Count -eq 0) {
    throw 'No NOVA-owned PowerShell files were found to analyze.'
}

$findings = @(
    foreach ($file in $files) {
        Invoke-ScriptAnalyzer -Path $file.FullName
    }
)

if ($findings.Count -gt 0) {
    $findings | Select-Object Severity, RuleName, ScriptName, Line, Message |
        Format-Table -Wrap -AutoSize | Out-String -Width 220 | Write-Output
    throw "PSScriptAnalyzer reported $($findings.Count) finding(s) in NOVA-owned PowerShell files."
}

Write-Output "PSScriptAnalyzer clean: $($files.Count) NOVA-owned PowerShell file(s) analyzed."
