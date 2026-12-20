<#
.SYNOPSIS
    Spike A out-of-process PowerShell worker using the NOVA host protocol.
.DESCRIPTION
    Reads length-limited UTF-8 JSON request lines from standard input and writes one
    protocol JSON response per line to standard output. Only three allowlisted module
    functions are accepted. Standard output carries protocol messages only.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
$InformationPreference = 'SilentlyContinue'

$script:MaxLineLength = 65536
$script:ModuleId = 'nova.spike.echo'
$script:AllowedFunctions = @('Get-NovaSpikeEcho', 'Test-NovaSpikeSlow', 'Test-NovaSpikeFailure')
$script:AllowedRequestFields = @('schemaVersion', 'correlationId', 'moduleId', 'functionId', 'parameters', 'timeoutMs')

function Write-ProtocolLine {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Json
    )

    [Console]::Out.WriteLine($Json)
    [Console]::Out.Flush()
}

function Write-ProtocolInitFailure {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$ErrorCode,

        [Parameter(Mandatory)]
        [string]$SafeMessage
    )

    $payload = [ordered]@{
        protocolVersion = 1
        status          = 'InitFailed'
        errorCode       = $ErrorCode
        safeMessage     = $SafeMessage
    }
    Write-ProtocolLine (ConvertTo-Json -InputObject $payload -Compress -Depth 6)
}

function Test-AllowedParameterSet {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Parameters,

        [Parameter(Mandatory)]
        [string]$FunctionId
    )

    $allowed = switch ($FunctionId) {
        'Get-NovaSpikeEcho' { @('text', 'repeat') }
        'Test-NovaSpikeSlow' { @('delayMilliseconds') }
        'Test-NovaSpikeFailure' { @('message') }
        default { @() }
    }

    foreach ($key in $Parameters.Keys) {
        if ($allowed -notcontains [string]$key) {
            return $false
        }
    }
    return $true
}

function Invoke-AllowedFunction {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$FunctionId,

        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Parameters
    )

    if (-not (Test-AllowedParameterSet -Parameters $Parameters -FunctionId $FunctionId)) {
        throw [System.ArgumentException]::new('parameter_not_allowed')
    }

    $value = $null
    switch ($FunctionId) {
        'Get-NovaSpikeEcho' {
            if (-not $Parameters.Contains('text')) {
                throw [System.ArgumentException]::new('parameter_missing_text')
            }
            $text = [string]$Parameters['text']
            $repeat = 1
            if ($Parameters.Contains('repeat')) {
                $repeatValue = $Parameters['repeat']
                if (-not ($repeatValue -is [int] -or $repeatValue -is [long])) {
                    throw [System.ArgumentException]::new('parameter_invalid_repeat')
                }
                $repeat = [int]$repeatValue
                if ($repeat -lt 1 -or $repeat -gt 5) {
                    throw [System.ArgumentException]::new('parameter_invalid_repeat')
                }
            }
            if ([string]::IsNullOrWhiteSpace($text) -or $text.Length -gt 128) {
                throw [System.ArgumentException]::new('parameter_invalid_text')
            }
            $value = Get-NovaSpikeEcho -Text $text -Repeat $repeat
        }
        'Test-NovaSpikeSlow' {
            $delay = 5000
            if ($Parameters.Contains('delayMilliseconds')) {
                $delayValue = $Parameters['delayMilliseconds']
                if (-not ($delayValue -is [int] -or $delayValue -is [long])) {
                    throw [System.ArgumentException]::new('parameter_invalid_delay')
                }
                $delay = [int]$delayValue
                if ($delay -lt 1 -or $delay -gt 30000) {
                    throw [System.ArgumentException]::new('parameter_invalid_delay')
                }
            }
            $value = Test-NovaSpikeSlow -DelayMilliseconds $delay
        }
        'Test-NovaSpikeFailure' {
            $message = 'Expected spike failure.'
            if ($Parameters.Contains('message')) {
                $message = [string]$Parameters['message']
                if ([string]::IsNullOrWhiteSpace($message) -or $message.Length -gt 200) {
                    throw [System.ArgumentException]::new('parameter_invalid_message')
                }
            }
            $value = Test-NovaSpikeFailure -Message $message
        }
        default {
            throw [System.ArgumentException]::new('function_not_allowed')
        }
    }

    return $value
}

$modulePath = $env:NOVA_SPIKE_MODULE_PATH
$expectedHash = $env:NOVA_SPIKE_MODULE_SHA256
$moduleScriptPath = if ([string]::IsNullOrWhiteSpace($modulePath)) { $null } else { Join-Path $modulePath 'NovaSpikeModule.psm1' }
if ([string]::IsNullOrWhiteSpace($modulePath) -or -not (Test-Path -LiteralPath $moduleScriptPath -PathType Leaf)) {
    Write-ProtocolInitFailure -ErrorCode 'module_missing' -SafeMessage 'The approved module path is unavailable.'
    exit 2
}
if ([string]::IsNullOrWhiteSpace($expectedHash)) {
    Write-ProtocolInitFailure -ErrorCode 'module_hash_missing' -SafeMessage 'The approved module hash is unavailable.'
    exit 2
}

$actualHash = (Get-FileHash -LiteralPath $moduleScriptPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualHash -ne $expectedHash.ToLowerInvariant()) {
    Write-ProtocolInitFailure -ErrorCode 'module_hash_mismatch' -SafeMessage 'The approved module hash does not match.'
    exit 2
}

try {
    $moduleManifest = Import-Module -Name (Join-Path $modulePath 'NovaSpikeModule.psd1') -Force -PassThru -ErrorAction Stop
    $loadedModule = @($moduleManifest | Where-Object { $_.Name -eq 'NovaSpikeModule' }) | Select-Object -First 1
    if ($null -eq $loadedModule) {
        throw [System.InvalidOperationException]::new('module_load_failed')
    }
    $moduleVersion = $loadedModule.Version.ToString()
    $exportedFunctions = @($loadedModule.ExportedFunctions.Keys)
    foreach ($exported in $exportedFunctions) {
        if ($script:AllowedFunctions -notcontains $exported) {
            throw [System.InvalidOperationException]::new('module_export_not_allowed')
        }
    }
    foreach ($required in $script:AllowedFunctions) {
        if ($exportedFunctions -notcontains $required) {
            throw [System.InvalidOperationException]::new('module_export_missing')
        }
    }
} catch {
    Write-ProtocolInitFailure -ErrorCode 'module_load_failed' -SafeMessage 'The approved module could not be loaded safely.'
    exit 3
}

$ready = [ordered]@{
    protocolVersion = 1
    status          = 'Ready'
    moduleId        = $script:ModuleId
    moduleVersion   = $moduleVersion
    moduleSha256    = $actualHash
    psVersion       = $PSVersionTable.PSVersion.ToString()
    psEdition       = [string]$PSVersionTable.PSEdition
}
Write-ProtocolLine (ConvertTo-Json -InputObject $ready -Compress -Depth 6)

while ($true) {
    $line = [Console]::In.ReadLine()
    if ($null -eq $line) {
        break
    }

    $correlationId = ''
    $functionId = ''
    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $status = 'Rejected'
    $errorCode = 'invalid_request'
    $safeMessage = 'The request was rejected.'
    $data = $null
    $responseFunctionId = ''

    try {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -gt $script:MaxLineLength) {
            $errorCode = 'request_size_or_empty'
            $safeMessage = 'The request must be non-empty and within the size limit.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        $request = $line | ConvertFrom-Json -AsHashtable -ErrorAction Stop
        if ($request -isnot [System.Collections.IDictionary]) {
            $errorCode = 'request_not_object'
            $safeMessage = 'The request must be a JSON object.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        foreach ($field in $request.Keys) {
            if ($script:AllowedRequestFields -notcontains [string]$field) {
                $errorCode = 'request_field_not_allowed'
                $safeMessage = 'The request contains an unsupported field.'
                throw [System.ArgumentException]::new('request_rejected')
            }
        }

        if ($request.Contains('correlationId')) {
            $candidateCorrelation = [string]$request['correlationId']
            if ($candidateCorrelation.Length -gt 0 -and $candidateCorrelation.Length -le 64) {
                $correlationId = $candidateCorrelation
            }
        }
        if ($request.Contains('functionId')) {
            $candidateFunction = [string]$request['functionId']
            if ($candidateFunction.Length -le 64) {
                $functionId = $candidateFunction
                $responseFunctionId = $candidateFunction
            }
        }
        if (-not $request.Contains('schemaVersion') -or [int]$request['schemaVersion'] -ne 1) {
            $errorCode = 'unsupported_schema_version'
            $safeMessage = 'Only protocol schema version 1 is supported.'
            throw [System.ArgumentException]::new('request_rejected')
        }
        if ([string]::IsNullOrWhiteSpace($correlationId)) {
            $errorCode = 'correlation_id_required'
            $safeMessage = 'A correlation identifier is required.'
            throw [System.ArgumentException]::new('request_rejected')
        }
        if (-not $request.Contains('moduleId') -or [string]$request['moduleId'] -ne $script:ModuleId) {
            $errorCode = 'module_not_allowed'
            $safeMessage = 'The request does not name the approved module.'
            throw [System.ArgumentException]::new('request_rejected')
        }
        if ($script:AllowedFunctions -notcontains $functionId) {
            $errorCode = 'function_not_allowed'
            $safeMessage = 'The requested function is not approved.'
            throw [System.ArgumentException]::new('request_rejected')
        }
        if (-not $request.Contains('parameters') -or $request['parameters'] -isnot [System.Collections.IDictionary]) {
            $errorCode = 'parameters_required'
            $safeMessage = 'Typed parameters must be supplied as an object.'
            throw [System.ArgumentException]::new('request_rejected')
        }
        $parameters = $request['parameters']
        if (-not (Test-AllowedParameterSet -Parameters $parameters -FunctionId $functionId)) {
            $errorCode = 'parameter_not_allowed'
            $safeMessage = 'The request contains an unsupported parameter.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        try {
            $invocationResult = Invoke-AllowedFunction -FunctionId $functionId -Parameters $parameters
        } catch {
            $message = $_.Exception.Message
            if ($message -like 'parameter_*' -or $message -like 'function_*') {
                $errorCode = $message
                $safeMessage = 'The typed parameters did not pass validation.'
                throw [System.ArgumentException]::new('request_rejected')
            }
            $status = 'Failed'
            $errorCode = 'function_failed'
            $safeMessage = 'The approved PowerShell function failed. Diagnostics were redacted.'
            $data = $null
            $invocationResult = $null
        }

        if ($status -eq 'Rejected' -and $null -ne $invocationResult) {
            if ($null -eq $invocationResult -or $invocationResult -isnot [pscustomobject]) {
                $status = 'Failed'
                $errorCode = 'invalid_output'
                $safeMessage = 'The function did not return one structured object.'
                $data = $null
            } else {
                $status = 'Succeeded'
                $errorCode = $null
                $safeMessage = $null
                $data = $invocationResult
            }
        }
    } catch {
        if ($status -ne 'Failed') {
            $status = 'Rejected'
            if ([string]::IsNullOrWhiteSpace($errorCode)) {
                $errorCode = 'invalid_request'
            }
            $data = $null
        }
    }

    $stopwatch.Stop()
    $response = [ordered]@{
        schemaVersion = 1
        correlationId = $correlationId
        status        = $status
        data          = $data
        warnings      = @()
        errorCode     = $errorCode
        safeMessage   = $safeMessage
        startedUtc    = $startedUtc
        durationMs    = [Math]::Round($stopwatch.Elapsed.TotalMilliseconds, 3)
        moduleId      = $script:ModuleId
        moduleVersion = $moduleVersion
        functionId    = $responseFunctionId
    }
    Write-ProtocolLine (ConvertTo-Json -InputObject $response -Compress -Depth 8)
}
