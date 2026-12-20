BeforeAll {
    $script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    $script:ManifestPath = Join-Path $script:RepoRoot 'spikes\NOVA.Spike.PowerShell\modules\NovaSpikeModule\NovaSpikeModule.psd1'
    $script:ModulePath = Join-Path $script:RepoRoot 'spikes\NOVA.Spike.PowerShell\modules\NovaSpikeModule\NovaSpikeModule.psm1'
    Import-Module -Name $script:ManifestPath -Force
}

AfterAll {
    Remove-Module -Name 'NovaSpikeModule' -Force -ErrorAction SilentlyContinue
}

Describe 'NovaSpikeModule manifest and export surface' {
    It 'exports only the three allowlisted harmless functions' {
        $exported = @(Get-Command -Module 'NovaSpikeModule' | Select-Object -ExpandProperty Name | Sort-Object)
        $exported | Should -Be @('Get-NovaSpikeEcho', 'Test-NovaSpikeFailure', 'Test-NovaSpikeSlow')
    }

    It 'has a valid manifest and version 1.0.0' {
        $manifest = Test-ModuleManifest -Path $script:ManifestPath
        $manifest.Version.ToString() | Should -Be '1.0.0'
        $manifest.PowerShellVersion.ToString() | Should -Be '7.4'
    }

    It 'does not contain dynamic execution or process-launch constructs' {
        $source = Get-Content -LiteralPath $script:ModulePath -Raw
        $source | Should -Not -Match 'Invoke-Expression'
        $source | Should -Not -Match 'Start-Process'
        $source | Should -Not -Match '\[scriptblock\]::Create'
        $source | Should -Not -Match 'Add-Type'
    }
}

Describe 'Get-NovaSpikeEcho' {
    It 'trims text and repeats the length calculation' {
        $result = Get-NovaSpikeEcho -Text '  NOVA host  ' -Repeat 2
        $result.schemaVersion | Should -Be 1
        $result.text | Should -Be 'NOVA host'
        $result.repeat | Should -Be 2
        $result.length | Should -Be 18
    }

    It 'defaults repeat to 1' {
        $result = Get-NovaSpikeEcho -Text 'NOVA'
        $result.repeat | Should -Be 1
        $result.length | Should -Be 4
    }

    It 'accepts a maximum-length text' {
        $result = Get-NovaSpikeEcho -Text ('a' * 128) -Repeat 5
        $result.length | Should -Be 640
    }

    It 'rejects empty, whitespace-only, oversized and out-of-range input' {
        { Get-NovaSpikeEcho -Text '' } | Should -Throw
        { Get-NovaSpikeEcho -Text '   ' } | Should -Throw
        { Get-NovaSpikeEcho -Text ('a' * 129) } | Should -Throw
        { Get-NovaSpikeEcho -Text 'NOVA' -Repeat 0 } | Should -Throw
        { Get-NovaSpikeEcho -Text 'NOVA' -Repeat 6 } | Should -Throw
    }
}

Describe 'Test-NovaSpikeSlow' {
    It 'completes a bounded delay and returns structured output' {
        $result = Test-NovaSpikeSlow -DelayMilliseconds 10
        $result.schemaVersion | Should -Be 1
        $result.completed | Should -BeTrue
        $result.delayMs | Should -Be 10
    }

    It 'rejects an out-of-range delay' {
        { Test-NovaSpikeSlow -DelayMilliseconds 0 } | Should -Throw
        { Test-NovaSpikeSlow -DelayMilliseconds 30001 } | Should -Throw
    }
}

Describe 'Test-NovaSpikeFailure' {
    It 'throws the supplied message for error-isolation tests' {
        { Test-NovaSpikeFailure -Message 'Expected spike failure.' } | Should -Throw -ExpectedMessage '*Expected spike failure.*'
    }

    It 'rejects an empty message' {
        { Test-NovaSpikeFailure -Message '' } | Should -Throw
    }
}
