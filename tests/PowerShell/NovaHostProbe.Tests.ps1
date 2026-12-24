BeforeAll {
    $script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    $script:ManifestPath = Join-Path $script:RepoRoot 'src\NOVA.PowerShell\assets\modules\NovaHostProbe\NovaHostProbe.psd1'
    $script:ModulePath = Join-Path $script:RepoRoot 'src\NOVA.PowerShell\assets\modules\NovaHostProbe\NovaHostProbe.psm1'
    $script:WorkerPath = Join-Path $script:RepoRoot 'src\NOVA.PowerShell\assets\worker\NovaPowerShellWorker.ps1'
    Import-Module -Name $script:ManifestPath -Force
}

AfterAll {
    Remove-Module -Name 'NovaHostProbe' -Force -ErrorAction SilentlyContinue
}

Describe 'NovaHostProbe manifest and export surface' {
    It 'exports only the six allowlisted harmless functions' {
        $exported = @(Get-Command -Module 'NovaHostProbe' | Select-Object -ExpandProperty Name | Sort-Object)
        $exported | Should -Be @(
            'Get-NovaHostProbeEcho',
            'Test-NovaHostProbeDelay',
            'Test-NovaHostProbeEnvironment',
            'Test-NovaHostProbeFailure',
            'Test-NovaHostProbeInvalidOutput',
            'Write-NovaHostProbeStream'
        )
    }

    It 'has a valid manifest and version 1.0.0' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath
        $manifest.Version.ToString() | Should -Be '1.0.0'
        $manifest.PowerShellVersion.ToString() | Should -Be '7.4'
    }

    It 'does not contain dynamic execution, process, network or write constructs' {
        $source = Get-Content -LiteralPath $script:ModulePath -Raw
        $source | Should -Not -Match 'Invoke-Expression'
        $source | Should -Not -Match 'Start-Process'
        $source | Should -Not -Match 'Invoke-WebRequest'
        $source | Should -Not -Match '\[scriptblock\]::Create'
        $source | Should -Not -Match 'Add-Type'
        $source | Should -Not -Match 'Set-Content'
        $source | Should -Not -Match 'System\.IO\.File'
    }

    It 'keeps the production worker protocol bounded and policy-blocking' {
        $workerSource = Get-Content -LiteralPath $script:WorkerPath -Raw
        $workerSource | Should -Match 'MaxLineLength = 65536'
        $workerSource | Should -Match 'function global:Start-Process'
        $workerSource | Should -Match 'function global:Invoke-WebRequest'
        $workerSource | Should -Match 'function global:Set-Content'
        $workerSource | Should -Match 'function global:Invoke-Expression'
        $workerSource | Should -Match 'Test-JsonDuplicateProperty'
    }
}

Describe 'Get-NovaHostProbeEcho' {
    It 'trims text and repeats the length calculation' {
        $result = Get-NovaHostProbeEcho -Text '  NOVA host  ' -Repeat 2
        $result.schemaVersion | Should -Be 1
        $result.text | Should -Be 'NOVA host'
        $result.repeat | Should -Be 2
        $result.length | Should -Be 18
    }

    It 'defaults repeat to 1' {
        $result = Get-NovaHostProbeEcho -Text 'NOVA'
        $result.repeat | Should -Be 1
        $result.length | Should -Be 4
    }

    It 'treats script-like text literally' {
        $text = '$(Remove-Item -Recurse .); "quoted"'
        $result = Get-NovaHostProbeEcho -Text $text
        $result.text | Should -BeExactly $text
    }

    It 'rejects empty, whitespace-only, oversized and out-of-range input' {
        { Get-NovaHostProbeEcho -Text '' } | Should -Throw
        { Get-NovaHostProbeEcho -Text '   ' } | Should -Throw
        { Get-NovaHostProbeEcho -Text ('a' * 513) } | Should -Throw
        { Get-NovaHostProbeEcho -Text 'NOVA' -Repeat 0 } | Should -Throw
        { Get-NovaHostProbeEcho -Text 'NOVA' -Repeat 6 } | Should -Throw
    }
}

Describe 'Test-NovaHostProbeDelay' {
    It 'returns completed state and bounded delay value' {
        $result = Test-NovaHostProbeDelay -DelayMilliseconds 1
        $result.schemaVersion | Should -Be 1
        $result.completed | Should -BeTrue
        $result.delayMs | Should -Be 1
    }

    It 'rejects out-of-range delays' {
        { Test-NovaHostProbeDelay -DelayMilliseconds 0 } | Should -Throw
        { Test-NovaHostProbeDelay -DelayMilliseconds 30001 } | Should -Throw
    }
}

Describe 'Test-NovaHostProbeFailure and Test-NovaHostProbeInvalidOutput' {
    It 'throws with the supplied diagnostic fixture message' {
        { Test-NovaHostProbeFailure -Message 'probe failure fixture' } | Should -Throw
    }

    It 'returns output that violates the declared host output schema' {
        $result = Test-NovaHostProbeInvalidOutput
        $result.schemaVersion | Should -BeOfType [string]
        $result.schemaVersion | Should -Be 'not-an-integer'
        $result.unexpected | Should -BeTrue
    }
}

Describe 'Write-NovaHostProbeStream' {
    It 'emits a warning fixture while returning completed output' {
        $warnings = $null
        $result = Write-NovaHostProbeStream -WarningAction SilentlyContinue -WarningVariable warnings
        $result.schemaVersion | Should -Be 1
        $result.completed | Should -BeTrue
        @($warnings).Count | Should -Be 1
    }
}

Describe 'Test-NovaHostProbeEnvironment' {
    It 'reports variable presence and length without returning the raw value' {
        $previous = [Environment]::GetEnvironmentVariable('NOVA_PESTER_PROBE_VAR')
        try {
            [Environment]::SetEnvironmentVariable('NOVA_PESTER_PROBE_VAR', 'pester-secret')
            $result = Test-NovaHostProbeEnvironment -VariableName 'NOVA_PESTER_PROBE_VAR'
            $result.schemaVersion | Should -Be 1
            $result.variablePresent | Should -BeTrue
            $result.variableLength | Should -Be 13
            ($result | ConvertTo-Json -Compress) | Should -Not -Match 'pester-secret'
        }
        finally {
            [Environment]::SetEnvironmentVariable('NOVA_PESTER_PROBE_VAR', $previous)
        }
    }

    It 'reports missing variables as absent with zero length' {
        $result = Test-NovaHostProbeEnvironment -VariableName 'NOVA_PESTER_MISSING_VAR'
        $result.variablePresent | Should -BeFalse
        $result.variableLength | Should -Be 0
        $result.unexpectedEnvironmentKeyCount | Should -BeOfType [int]
    }
}
