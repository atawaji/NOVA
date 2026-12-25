<#
.SYNOPSIS
    Launches the NOVA shell once per route using an isolated data directory.
.DESCRIPTION
    Local Phase 1/F01 smoke test. Writes a valid settings document selecting each
    registered start route, launches NOVA with the launch marker/autoclose hooks,
    and verifies the process exits cleanly and reports window-loaded. Also checks
    that each launch produced a shell.start activity record. Does not touch the
    normal per-user NOVA data directory.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$ExePath = '',
    [int]$AutocloseMs = 1200
)

$ErrorActionPreference = 'Stop'

$routes = @(
    'dashboard',
    'assistant',
    'console',
    'automation',
    'system',
    'files',
    'applications',
    'capabilities',
    'plugins',
    'activity',
    'settings',
    'help',
    'experimental'
)

if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $RepoRoot 'src\NOVA.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NOVA.exe'
}
if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
    throw "NOVA executable not found: $ExePath"
}

$smokeRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("nova-smoke-" + [Guid]::NewGuid().ToString('N'))
$settingsDirectory = Join-Path $smokeRoot 'settings'
$settingsPath = Join-Path $settingsDirectory 'settings.json'
$activityPath = Join-Path $smokeRoot 'activity.jsonl'
$markerPath = Join-Path $smokeRoot 'window-loaded.marker'
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$previousMarker = $env:NOVA_APP_MARKER
$previousAutoclose = $env:NOVA_APP_AUTOCLOSE_MS
$previousDataDir = $env:NOVA_DATA_DIR

$results = @()
try {
    New-Item -ItemType Directory -Path $settingsDirectory -Force | Out-Null
    $env:NOVA_APP_MARKER = $markerPath
    $env:NOVA_APP_AUTOCLOSE_MS = $AutocloseMs.ToString()
    $env:NOVA_DATA_DIR = $smokeRoot

    foreach ($route in $routes) {
        $json = '{"schemaVersion":1,"application":{"startRouteId":"' + $route + '"}}'
        [System.IO.File]::WriteAllText($settingsPath, $json, $utf8NoBom)
        if (Test-Path -LiteralPath $markerPath) {
            Remove-Item -LiteralPath $markerPath -Force
        }

        $process = Start-Process -FilePath $ExePath -PassThru -Wait
        $markerText = if (Test-Path -LiteralPath $markerPath) {
            [System.IO.File]::ReadAllText($markerPath)
        }
        else {
            ''
        }

        $results += [pscustomobject]@{
            Route = $route
            ExitCode = $process.ExitCode
            Marker = $markerText.Trim() -eq 'window-loaded'
        }
    }

    $results | Format-Table -AutoSize | Out-String -Width 120 | Write-Output

    $failed = @($results | Where-Object { $_.ExitCode -ne 0 -or -not $_.Marker })
    if ($failed.Count -gt 0) {
        throw "Route smoke failed for: $((($failed | ForEach-Object { $_.Route }) -join ', '))"
    }

    if (-not (Test-Path -LiteralPath $activityPath -PathType Leaf)) {
        throw "Activity log was not created: $activityPath"
    }

    $activityText = [System.IO.File]::ReadAllText($activityPath)
    $startCount = ([regex]::Matches($activityText, '"action":"shell\.start"')).Count
    if ($startCount -lt $routes.Count) {
        throw "Expected at least $($routes.Count) shell.start activity records, found $startCount."
    }

    Write-Output "Activity records verified: $startCount shell.start events."
    Write-Output 'PHASE 1 ROUTE SMOKE PASS'
}
finally {
    $env:NOVA_APP_MARKER = $previousMarker
    $env:NOVA_APP_AUTOCLOSE_MS = $previousAutoclose
    $env:NOVA_DATA_DIR = $previousDataDir
    if (Test-Path -LiteralPath $smokeRoot) {
        Remove-Item -LiteralPath $smokeRoot -Recurse -Force
    }
}
