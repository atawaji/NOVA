Set-StrictMode -Version Latest

function Get-NovaHostProbeEcho {
    <#
    .SYNOPSIS
        Returns harmless structured data so the host protocol can prove typed binding.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 512)]
        [string]$Text,

        [Parameter()]
        [ValidateRange(1, 5)]
        [int]$Repeat = 1
    )

    $normalized = $Text.Trim()
    if ($normalized.Length -eq 0) {
        throw [System.ArgumentException]::new('Text must contain a non-whitespace character.')
    }

    [pscustomobject]@{
        schemaVersion = 1
        text          = $normalized
        repeat        = $Repeat
        length        = $normalized.Length * $Repeat
    }
}

function Test-NovaHostProbeDelay {
    <#
    .SYNOPSIS
        Waits for a bounded interval so timeout and cancellation can be tested safely.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter()]
        [ValidateRange(1, 30000)]
        [int]$DelayMilliseconds = 250
    )

    Start-Sleep -Milliseconds $DelayMilliseconds

    [pscustomobject]@{
        schemaVersion = 1
        completed     = $true
        delayMs       = $DelayMilliseconds
    }
}

function Test-NovaHostProbeFailure {
    <#
    .SYNOPSIS
        Always fails with the supplied message so error redaction can be tested.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter()]
        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 200)]
        [string]$Message = 'Expected host probe failure.'
    )

    throw [System.InvalidOperationException]::new($Message)
}

function Test-NovaHostProbeInvalidOutput {
    <#
    .SYNOPSIS
        Returns output that violates the declared host output schema.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param()

    [pscustomobject]@{
        schemaVersion = 'not-an-integer'
        text          = 'invalid output fixture'
        unexpected    = $true
    }
}

function Write-NovaHostProbeStream {
    <#
    .SYNOPSIS
        Writes diagnostic streams that must never leak raw content to the host result.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param()

    Write-Verbose -Message 'probe-verbose-secret-value'
    Write-Information -MessageData 'probe-information-secret-value'
    Write-Warning -Message 'probe-warning-secret-value'

    [pscustomobject]@{
        schemaVersion = 1
        completed     = $true
    }
}

function Test-NovaHostProbeEnvironment {
    <#
    .SYNOPSIS
        Reports constrained worker environment facts without returning raw values.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidatePattern('^[A-Za-z_][A-Za-z0-9_]{0,63}$')]
        [string]$VariableName
    )

    $variableValue = [Environment]::GetEnvironmentVariable($VariableName)
    $environmentVariables = [Environment]::GetEnvironmentVariables()
    $allowedKeys = @(
        'SystemRoot',
        'SystemDrive',
        'WINDIR',
        'windir',
        'TEMP',
        'TMP',
        'PSModulePath',
        'POWERSHELL_TELEMETRY_OPTOUT',
        'POWERSHELL_UPDATECHECK',
        'DOTNET_CLI_TELEMETRY_OPTOUT',
        'DOTNET_NOLOGO',
        'PATH',
        'PATHEXT',
        'PSExecutionPolicyPreference'
    )
    $unexpectedCount = 0
    foreach ($key in $environmentVariables.Keys) {
        $keyText = [string]$key
        if ($allowedKeys -contains $keyText) {
            continue
        }

        if ($keyText.StartsWith('NOVA_', [System.StringComparison]::Ordinal)) {
            continue
        }

        $unexpectedCount++
    }

    $modulePath = [string]$environmentVariables['PSModulePath']
    $telemetryOptOut = [string]$environmentVariables['POWERSHELL_TELEMETRY_OPTOUT']
    $currentDirectory = (Get-Location -PSProvider FileSystem).ProviderPath
    $tempDirectory = [string]$environmentVariables['TEMP']
    $workingDirectoryMatchesTemp = $false
    if (-not [string]::IsNullOrWhiteSpace($tempDirectory)) {
        $normalizedCurrent = [System.IO.Path]::GetFullPath($currentDirectory)
        $normalizedTemp = [System.IO.Path]::GetFullPath($tempDirectory)
        $workingDirectoryMatchesTemp = [string]::Equals(
            $normalizedCurrent,
            $normalizedTemp,
            [System.StringComparison]::OrdinalIgnoreCase)
    }

    [pscustomobject]@{
        schemaVersion                  = 1
        variablePresent                = -not [string]::IsNullOrEmpty($variableValue)
        variableLength                 = if ($null -eq $variableValue) { 0 } else { $variableValue.Length }
        modulePathEmpty                = [string]::IsNullOrEmpty($modulePath)
        telemetryOptOut                = $telemetryOptOut -eq '1'
        unexpectedEnvironmentKeyCount  = $unexpectedCount
        workingDirectoryMatchesTemp    = $workingDirectoryMatchesTemp
    }
}

Export-ModuleMember -Function @(
    'Get-NovaHostProbeEcho',
    'Test-NovaHostProbeDelay',
    'Test-NovaHostProbeFailure',
    'Test-NovaHostProbeInvalidOutput',
    'Write-NovaHostProbeStream',
    'Test-NovaHostProbeEnvironment'
)

