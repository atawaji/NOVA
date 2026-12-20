Set-StrictMode -Version Latest

function Get-NovaSpikeEcho {
    <#
    .SYNOPSIS
        Returns a harmless structured echo used to prove typed parameter binding.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 128)]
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

function Test-NovaSpikeSlow {
    <#
    .SYNOPSIS
        Sleeps for a bounded duration so cancellation and timeout behaviour can be measured.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter()]
        [ValidateRange(1, 30000)]
        [int]$DelayMilliseconds = 5000
    )

    Start-Sleep -Milliseconds $DelayMilliseconds

    [pscustomobject]@{
        schemaVersion = 1
        completed     = $true
        delayMs       = $DelayMilliseconds
    }
}

function Test-NovaSpikeFailure {
    <#
    .SYNOPSIS
        Always throws so error isolation can be measured without touching the OS.
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter()]
        [ValidateNotNullOrEmpty()]
        [ValidateLength(1, 200)]
        [string]$Message = 'Expected spike failure.'
    )

    throw [System.InvalidOperationException]::new($Message)
}

Export-ModuleMember -Function @('Get-NovaSpikeEcho', 'Test-NovaSpikeSlow', 'Test-NovaSpikeFailure')
