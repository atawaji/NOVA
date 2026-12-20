<#
.SYNOPSIS
    Verifies NOVA blueprint pack hashes, index completeness and total count.
.DESCRIPTION
    Checks every SHA-256 in NOVA_Blueprint_Pack/SHA256SUMS.txt, confirms that
    PACK_INDEX.md lists every hashed pack file (including itself in the total), and
    fails with a non-zero exit when anything is missing, extra or mismatched.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'

$packRoot = Join-Path $RepoRoot 'NOVA_Blueprint_Pack'
$sumPath = Join-Path $packRoot 'SHA256SUMS.txt'
$indexPath = Join-Path $packRoot 'PACK_INDEX.md'
if (-not (Test-Path -LiteralPath $sumPath -PathType Leaf)) {
    throw "Missing blueprint pack hash file: $sumPath"
}
if (-not (Test-Path -LiteralPath $indexPath -PathType Leaf)) {
    throw "Missing blueprint pack index: $indexPath"
}

$mismatches = [System.Collections.Generic.List[string]]::new()
$sumPaths = [System.Collections.Generic.List[string]]::new()
$checked = 0
foreach ($line in [System.IO.File]::ReadAllLines($sumPath)) {
    if ([string]::IsNullOrWhiteSpace($line)) {
        continue
    }
    if ($line -notmatch '^([0-9a-f]{64})  (.+)$') {
        throw "Unparsed SHA256SUMS.txt line: $line"
    }
    $expected = $Matches[1]
    $relativePath = $Matches[2]
    $sumPaths.Add($relativePath)
    $fullPath = Join-Path $packRoot $relativePath
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        $mismatches.Add("missing:$relativePath")
        continue
    }
    $actual = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $expected) {
        $mismatches.Add($relativePath)
    }
    $checked++
}

$indexContent = [System.IO.File]::ReadAllText($indexPath)
$totalMatch = [regex]::Match($indexContent, 'Total documentation/plan files:\s*(\d+)')
if (-not $totalMatch.Success) {
    throw 'PACK_INDEX.md does not declare Total documentation/plan files.'
}
$declaredTotal = [int]$totalMatch.Groups[1].Value
$indexPaths = [System.Collections.Generic.List[string]]::new()
foreach ($match in [regex]::Matches($indexContent, '(?m)^- `([^`]+)`\s*$')) {
    $indexPaths.Add($match.Groups[1].Value)
}
$indexWithSelf = [System.Collections.Generic.List[string]]::new()
$indexWithSelf.Add('PACK_INDEX.md')
foreach ($path in $indexPaths) {
    $indexWithSelf.Add($path)
}

if ($declaredTotal -ne $indexWithSelf.Count) {
    $mismatches.Add("index-total:$declaredTotal!=expected:$($indexWithSelf.Count)")
}
foreach ($path in $sumPaths) {
    if ($indexWithSelf -notcontains $path) {
        $mismatches.Add("not-indexed:$path")
    }
}
foreach ($path in $indexWithSelf) {
    if ($sumPaths -notcontains $path) {
        $mismatches.Add("not-hashed:$path")
    }
}

if ($mismatches.Count -gt 0) {
    throw "Blueprint pack verification failed: $($mismatches -join ', ')"
}

Write-Output "Blueprint pack verified: $checked hashes, $($indexWithSelf.Count) indexed files, 0 mismatches."
