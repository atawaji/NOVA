<#
.SYNOPSIS
    Production NOVA out-of-process PowerShell worker using the host protocol.
.DESCRIPTION
    Reads length-limited UTF-8 JSON request lines from standard input and writes one
    protocol JSON response per line to standard output. Only approved module functions
    named in the host-supplied configuration are callable. Standard output carries
    protocol messages only. Child-process, network and filesystem-write cmdlets are
    blocked at the capability-policy level as defense in depth.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
$InformationPreference = 'SilentlyContinue'
$VerbosePreference = 'SilentlyContinue'
$DebugPreference = 'SilentlyContinue'

[Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$env:PSModulePath = ''

$script:MaxLineLength = 65536
$script:MaxWarnings = 16
$script:ProtocolVersion = 1
$script:AllowedRequestFields = @(
    'schemaVersion',
    'correlationId',
    'moduleId',
    'functionId',
    'parameters',
    'timeoutMs'
)
$script:FunctionSchemas = [System.Collections.Generic.Dictionary[string, object]]::new([System.StringComparer]::Ordinal)
$script:ModuleId = ''
$script:ModuleVersion = ''

function global:Start-Process {
    throw [System.UnauthorizedAccessException]::new('nova_policy_child_process')
}

function global:Start-Job {
    throw [System.UnauthorizedAccessException]::new('nova_policy_child_process')
}

function global:Start-ThreadJob {
    throw [System.UnauthorizedAccessException]::new('nova_policy_child_process')
}

function global:Invoke-WebRequest {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function global:Invoke-RestMethod {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function global:Test-NetConnection {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function global:Resolve-DnsName {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function global:Invoke-Expression {
    throw [System.UnauthorizedAccessException]::new('nova_policy_script_execution')
}

function global:Invoke-Command {
    throw [System.UnauthorizedAccessException]::new('nova_policy_script_execution')
}

function global:Add-Type {
    throw [System.UnauthorizedAccessException]::new('nova_policy_script_execution')
}

function global:Out-File {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Set-Content {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Add-Content {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Clear-Content {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Remove-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Move-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Copy-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Rename-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:New-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Set-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Set-ItemProperty {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:New-ItemProperty {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Remove-ItemProperty {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Rename-ItemProperty {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Clear-Item {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Set-Acl {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Export-Clixml {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Set-ExecutionPolicy {
    throw [System.UnauthorizedAccessException]::new('nova_policy_filesystem_write')
}

function global:Register-ScheduledTask {
    throw [System.UnauthorizedAccessException]::new('nova_policy_system_change')
}

function global:New-Service {
    throw [System.UnauthorizedAccessException]::new('nova_policy_system_change')
}

function global:Set-Service {
    throw [System.UnauthorizedAccessException]::new('nova_policy_system_change')
}

function global:Start-Service {
    throw [System.UnauthorizedAccessException]::new('nova_policy_system_change')
}

function global:Stop-Service {
    throw [System.UnauthorizedAccessException]::new('nova_policy_system_change')
}

function global:Install-Module {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function global:Save-Module {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function global:Start-BitsTransfer {
    throw [System.UnauthorizedAccessException]::new('nova_policy_network')
}

function Write-ProtocolLine {
    [CmdletBinding()]
    [OutputType([void])]
    param(
        [Parameter(Mandatory)]
        [string]$Json
    )

    [Console]::Out.WriteLine($Json)
    [Console]::Out.Flush()
}

function Write-ProtocolInitFailure {
    [CmdletBinding()]
    [OutputType([void])]
    param(
        [Parameter(Mandatory)]
        [string]$ErrorCode,

        [Parameter(Mandatory)]
        [string]$SafeMessage
    )

    $payload = [ordered]@{
        protocolVersion = $script:ProtocolVersion
        status          = 'InitFailed'
        errorCode       = $ErrorCode
        safeMessage     = $SafeMessage
    }
    Write-ProtocolLine (ConvertTo-Json -InputObject $payload -Compress -Depth 5)
}

function Get-SafeErrorCode {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]
        [System.Exception]$Exception,

        [Parameter(Mandatory)]
        [string]$DefaultCode
    )

    $message = [string]$Exception.Message
    if ($message -match '^[a-z][a-z0-9_]{0,63}$') {
        return $message
    }

    return $DefaultCode
}

function Read-ProtocolLine {
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    $builder = [System.Text.StringBuilder]::new()
    $tooLong = $false
    $readAny = $false

    while ($true) {
        $code = [Console]::In.Read()
        if ($code -lt 0) {
            if (-not $readAny -and $builder.Length -eq 0) {
                return $null
            }

            break
        }

        $readAny = $true
        if ($code -eq 10) {
            break
        }

        if ($code -eq 13) {
            continue
        }

        if ($builder.Length -ge $script:MaxLineLength) {
            $tooLong = $true
            continue
        }

        $null = $builder.Append([char]$code)
    }

    return @{
        TooLong = $tooLong
        Line    = $builder.ToString()
    }
}

function Test-JsonDuplicateProperty {
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)]
        [System.Text.Json.JsonElement]$Element
    )

    if ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Object) {
        $names = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($property in $Element.EnumerateObject()) {
            if (-not $names.Add($property.Name)) {
                return $true
            }

            if (Test-JsonDuplicateProperty -Element $property.Value) {
                return $true
            }
        }
    } elseif ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Array) {
        foreach ($item in $Element.EnumerateArray()) {
            if (Test-JsonDuplicateProperty -Element $item) {
                return $true
            }
        }
    }

    return $false
}

function Test-StrictJsonLine {
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)]
        [string]$Line
    )

    $options = [System.Text.Json.JsonDocumentOptions]::new()
    $options.AllowTrailingCommas = $false
    $options.CommentHandling = [System.Text.Json.JsonCommentHandling]::Disallow
    $options.MaxDepth = 8
    $document = [System.Text.Json.JsonDocument]::Parse($Line, $options)
    try {
        if ($document.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object) {
            return $false
        }

        return -not (Test-JsonDuplicateProperty -Element $document.RootElement)
    } finally {
        $document.Dispose()
    }
}

function Get-WorkerConfig {
    [CmdletBinding()]
    [OutputType([hashtable])]
    param()

    $rawConfig = [string]$env:NOVA_PS_HOST_CONFIG
    if ([string]::IsNullOrWhiteSpace($rawConfig)) {
        throw [System.InvalidOperationException]::new('config_missing')
    }

    $config = $rawConfig | ConvertFrom-Json -AsHashtable -ErrorAction Stop
    if ($config -isnot [System.Collections.IDictionary]) {
        throw [System.InvalidOperationException]::new('config_invalid')
    }

    $requiredFields = @(
        'protocolVersion',
        'moduleId',
        'moduleVersion',
        'moduleDirectory',
        'manifestFileName',
        'scriptFileName',
        'manifestSha256',
        'scriptSha256',
        'functions'
    )
    foreach ($field in $requiredFields) {
        if (-not $config.Contains($field)) {
            throw [System.InvalidOperationException]::new('config_invalid')
        }
    }

    $protocol = $config['protocolVersion']
    if (-not ($protocol -is [int] -or $protocol -is [long]) -or [long]$protocol -ne $script:ProtocolVersion) {
        throw [System.InvalidOperationException]::new('protocol_version_mismatch')
    }

    return $config
}

function Test-SafeChildPath {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]
        [string]$Directory,

        [Parameter(Mandatory)]
        [string]$FileName
    )

    $directoryFull = [System.IO.Path]::GetFullPath($Directory)
    $candidate = [System.IO.Path]::Combine($directoryFull, $FileName)
    $candidateFull = [System.IO.Path]::GetFullPath($candidate)
    if (-not [string]::Equals(
            [System.IO.Path]::GetDirectoryName($candidateFull),
            $directoryFull,
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw [System.InvalidOperationException]::new('module_path_invalid')
    }

    return $candidateFull
}

function Test-NoReparsePoint {
    [CmdletBinding()]
    [OutputType([void])]
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw [System.InvalidOperationException]::new('module_reparse_point')
    }
}

function Initialize-ApprovedModule {
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Config
    )

    $directory = [string]$Config['moduleDirectory']
    if ([string]::IsNullOrWhiteSpace($directory) -or -not [System.IO.Path]::IsPathFullyQualified($directory)) {
        throw [System.InvalidOperationException]::new('module_path_invalid')
    }

    $directoryFull = [System.IO.Path]::GetFullPath($directory)
    if (-not (Test-Path -LiteralPath $directoryFull -PathType Container)) {
        throw [System.InvalidOperationException]::new('module_missing')
    }

    Test-NoReparsePoint -Path $directoryFull
    $manifestPath = Test-SafeChildPath -Directory $directoryFull -FileName ([string]$Config['manifestFileName'])
    $scriptPath = Test-SafeChildPath -Directory $directoryFull -FileName ([string]$Config['scriptFileName'])
    foreach ($filePath in @($manifestPath, $scriptPath)) {
        if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) {
            throw [System.InvalidOperationException]::new('module_missing')
        }

        Test-NoReparsePoint -Path $filePath
        $length = (Get-Item -LiteralPath $filePath -Force).Length
        if ($length -le 0 -or $length -gt 262144) {
            throw [System.InvalidOperationException]::new('module_size_invalid')
        }
    }

    $actualManifestHash = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $actualScriptHash = (Get-FileHash -LiteralPath $scriptPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualManifestHash -ne ([string]$Config['manifestSha256']).ToLowerInvariant()) {
        throw [System.InvalidOperationException]::new('module_hash_mismatch')
    }

    if ($actualScriptHash -ne ([string]$Config['scriptSha256']).ToLowerInvariant()) {
        throw [System.InvalidOperationException]::new('module_hash_mismatch')
    }

    $functions = @($Config['functions'])
    if ($functions.Count -eq 0 -or $functions.Count -gt 64) {
        throw [System.InvalidOperationException]::new('config_invalid')
    }

    $allowedFunctionNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($functionConfig in $functions) {
        if ($functionConfig -isnot [System.Collections.IDictionary]) {
            throw [System.InvalidOperationException]::new('config_invalid')
        }

        $functionId = [string]$functionConfig['functionId']
        if ([string]::IsNullOrWhiteSpace($functionId) -or -not $allowedFunctionNames.Add($functionId)) {
            throw [System.InvalidOperationException]::new('config_invalid')
        }

        $parameterMap = [System.Collections.Generic.Dictionary[string, object]]::new([System.StringComparer]::Ordinal)
        $parameters = @($functionConfig['parameters'])
        if ($parameters.Count -gt 32) {
            throw [System.InvalidOperationException]::new('config_invalid')
        }

        foreach ($parameterConfig in $parameters) {
            if ($parameterConfig -isnot [System.Collections.IDictionary]) {
                throw [System.InvalidOperationException]::new('config_invalid')
            }

            $parameterName = [string]$parameterConfig['name']
            if ([string]::IsNullOrWhiteSpace($parameterName) -or $parameterMap.ContainsKey($parameterName)) {
                throw [System.InvalidOperationException]::new('config_invalid')
            }

            $parameterMap.Add($parameterName, $parameterConfig)
        }

        $script:FunctionSchemas.Add($functionId, $parameterMap)
    }

    $loadedModules = @(Import-Module -Name $manifestPath -Force -PassThru -ErrorAction Stop)
    if ($loadedModules.Count -ne 1) {
        throw [System.InvalidOperationException]::new('module_load_failed')
    }

    $loadedModule = $loadedModules[0]
    $moduleVersion = $loadedModule.Version.ToString()
    if ($moduleVersion -ne [string]$Config['moduleVersion']) {
        throw [System.InvalidOperationException]::new('module_version_mismatch')
    }

    if (-not [string]::Equals(
            [System.IO.Path]::GetFullPath([string]$loadedModule.ModuleBase),
            $directoryFull,
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw [System.InvalidOperationException]::new('module_path_invalid')
    }

    $exportedFunctions = @($loadedModule.ExportedFunctions.Keys)
    if ($exportedFunctions.Count -ne $allowedFunctionNames.Count) {
        throw [System.InvalidOperationException]::new('module_export_mismatch')
    }

    foreach ($exported in $exportedFunctions) {
        if (-not $allowedFunctionNames.Contains([string]$exported)) {
            throw [System.InvalidOperationException]::new('module_export_mismatch')
        }
    }

    return @{
        ModuleVersion       = $moduleVersion
        ManifestSha256      = $actualManifestHash
        ScriptSha256        = $actualScriptHash
    }
}

function Test-AllowedRequestField {
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Request
    )

    foreach ($field in $Request.Keys) {
        if ($script:AllowedRequestFields -cnotcontains [string]$field) {
            return $false
        }
    }

    return $true
}

function ConvertTo-ValidatedParameterSet {
    [CmdletBinding()]
    [OutputType([hashtable])]
    param(
        [Parameter(Mandatory)]
        [string]$FunctionId,

        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Parameters
    )

    $parameterMap = $script:FunctionSchemas[$FunctionId]
    foreach ($key in $Parameters.Keys) {
        $keyText = [string]$key
        if (-not $parameterMap.ContainsKey($keyText)) {
            throw [System.ArgumentException]::new('parameter_not_allowed')
        }
    }

    $bound = @{}
    foreach ($parameterName in $parameterMap.Keys) {
        $parameterSchema = $parameterMap[$parameterName]
        $required = [bool]$parameterSchema['required']
        if (-not $Parameters.Contains($parameterName)) {
            if ($required) {
                throw [System.ArgumentException]::new('parameter_missing')
            }

            continue
        }

        $value = $Parameters[$parameterName]
        $kind = [string]$parameterSchema['kind']
        switch ($kind) {
            'String' {
                if ($value -isnot [string]) {
                    throw [System.ArgumentException]::new('parameter_invalid_type')
                }

                $minimumLength = [int]$parameterSchema['minimumStringLength']
                $maximumLength = [int]$parameterSchema['maximumStringLength']
                if ($value.Length -lt $minimumLength -or $value.Length -gt $maximumLength) {
                    throw [System.ArgumentException]::new('parameter_invalid_length')
                }

                if ($value.Contains([char]0)) {
                    throw [System.ArgumentException]::new('parameter_invalid_value')
                }

                $bound[$parameterName] = $value
            }
            'Integer' {
                if (-not ($value -is [int] -or $value -is [long])) {
                    throw [System.ArgumentException]::new('parameter_invalid_type')
                }

                $integerValue = [long]$value
                $minimumValue = [long]$parameterSchema['minimumIntegerValue']
                $maximumValue = [long]$parameterSchema['maximumIntegerValue']
                if ($integerValue -lt $minimumValue -or $integerValue -gt $maximumValue) {
                    throw [System.ArgumentException]::new('parameter_invalid_range')
                }

                $bound[$parameterName] = $integerValue
            }
            'Boolean' {
                if ($value -isnot [bool]) {
                    throw [System.ArgumentException]::new('parameter_invalid_type')
                }

                $bound[$parameterName] = [bool]$value
            }
            default {
                throw [System.ArgumentException]::new('parameter_invalid_schema')
            }
        }
    }

    return $bound
}

function ConvertTo-SafeWarningList {
    [CmdletBinding()]
    [OutputType([string[]])]
    param(
        [AllowNull()]
        [object[]]$Warnings
    )

    if ($null -eq $Warnings -or $Warnings.Count -eq 0) {
        return [string[]]@()
    }

    $safe = [System.Collections.Generic.List[string]]::new()
    $count = [Math]::Min($Warnings.Count, $script:MaxWarnings)
    for ($index = 0; $index -lt $count; $index++) {
        $safe.Add('function_warning_redacted')
    }

    if ($Warnings.Count -gt $script:MaxWarnings) {
        $safe[$script:MaxWarnings - 1] = 'warnings_truncated'
    }

    return $safe.ToArray()
}

function Get-PolicyBlockedErrorCode {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]
        [string]$Message
    )

    switch ($Message) {
        'nova_policy_child_process' { return 'child_process_blocked' }
        'nova_policy_network' { return 'network_blocked' }
        'nova_policy_script_execution' { return 'script_execution_blocked' }
        'nova_policy_filesystem_write' { return 'filesystem_write_blocked' }
        'nova_policy_system_change' { return 'system_change_blocked' }
        default { return $null }
    }
}

function Write-ProtocolResponse {
    [CmdletBinding()]
    [OutputType([void])]
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary]$Response
    )

    $json = ConvertTo-Json -InputObject $Response -Compress -Depth 8
    if ([System.Text.Encoding]::UTF8.GetByteCount($json) -gt $script:MaxLineLength) {
        $Response['status'] = 'Failed'
        $Response['data'] = $null
        $Response['warnings'] = @()
        $Response['errorCode'] = 'response_too_large'
        $Response['safeMessage'] = 'The function output exceeded the protocol size limit.'
        $json = ConvertTo-Json -InputObject $Response -Compress -Depth 8
    }

    Write-ProtocolLine -Json $json
}

$config = $null
$moduleInfo = $null
try {
    $config = Get-WorkerConfig
    $script:ModuleId = [string]$config['moduleId']
    $moduleInfo = Initialize-ApprovedModule -Config $config
    $script:ModuleVersion = [string]$moduleInfo.ModuleVersion
} catch {
    $initCode = Get-SafeErrorCode -Exception $_.Exception -DefaultCode 'module_load_failed'
    Write-ProtocolInitFailure -ErrorCode $initCode -SafeMessage 'The approved PowerShell worker could not initialize safely.'
    exit 2
}

$ready = [ordered]@{
    protocolVersion      = $script:ProtocolVersion
    status               = 'Ready'
    moduleId             = $script:ModuleId
    moduleVersion        = $script:ModuleVersion
    moduleScriptSha256   = [string]$moduleInfo.ScriptSha256
    moduleManifestSha256 = [string]$moduleInfo.ManifestSha256
    psVersion            = $PSVersionTable.PSVersion.ToString()
    psEdition            = [string]$PSVersionTable.PSEdition
}
Write-ProtocolLine -Json (ConvertTo-Json -InputObject $ready -Compress -Depth 5)

while ($true) {
    $lineResult = Read-ProtocolLine
    if ($null -eq $lineResult) {
        break
    }

    $startedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $correlationId = ''
    $functionId = ''
    $responseFunctionId = ''
    $status = 'Rejected'
    $errorCode = 'invalid_request'
    $safeMessage = 'The request was rejected.'
    $data = $null
    $warnings = @()

    try {
        if ($lineResult.TooLong) {
            $errorCode = 'request_size_or_empty'
            $safeMessage = 'The request exceeded the protocol size limit.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        $line = [string]$lineResult.Line
        if ([string]::IsNullOrWhiteSpace($line)) {
            $errorCode = 'request_size_or_empty'
            $safeMessage = 'The request must be non-empty and within the size limit.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        try {
            $strictObject = Test-StrictJsonLine -Line $line
        } catch {
            $strictObject = $false
        }

        if (-not $strictObject) {
            $errorCode = 'invalid_json'
            $safeMessage = 'The request must be one strict JSON object without duplicate fields.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        $request = $line | ConvertFrom-Json -AsHashtable -ErrorAction Stop
        if ($request -isnot [System.Collections.IDictionary]) {
            $errorCode = 'request_not_object'
            $safeMessage = 'The request must be a JSON object.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        $candidateCorrelation = $request['correlationId']
        if ($candidateCorrelation -is [string] -and $candidateCorrelation.Length -le 64) {
            $correlationId = $candidateCorrelation
        }

        $candidateFunction = $request['functionId']
        if ($candidateFunction -is [string] -and $candidateFunction.Length -le 64) {
            $functionId = $candidateFunction
            $responseFunctionId = $candidateFunction
        }

        if (-not (Test-AllowedRequestField -Request $request)) {
            $errorCode = 'request_field_not_allowed'
            $safeMessage = 'The request contains an unsupported field.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        if (-not $request.Contains('schemaVersion')) {
            $errorCode = 'unsupported_schema_version'
            $safeMessage = 'Only protocol schema version 1 is supported.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        $schemaVersion = $request['schemaVersion']
        if (-not ($schemaVersion -is [int] -or $schemaVersion -is [long]) -or [long]$schemaVersion -ne $script:ProtocolVersion) {
            $errorCode = 'unsupported_schema_version'
            $safeMessage = 'Only protocol schema version 1 is supported.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        if ($correlationId -notmatch '^[A-Za-z0-9._:-]{1,64}$') {
            $errorCode = 'correlation_id_invalid'
            $safeMessage = 'A valid correlation identifier is required.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        if (-not $request.Contains('moduleId') -or $request['moduleId'] -isnot [string] -or [string]$request['moduleId'] -cne $script:ModuleId) {
            $errorCode = 'module_not_allowed'
            $safeMessage = 'The request does not name the approved module.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        if ([string]::IsNullOrEmpty($functionId) -or -not $script:FunctionSchemas.ContainsKey($functionId)) {
            $errorCode = 'function_not_allowed'
            $safeMessage = 'The requested function is not approved.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        if (-not $request.Contains('parameters') -or $request['parameters'] -isnot [System.Collections.IDictionary]) {
            $errorCode = 'parameters_required'
            $safeMessage = 'Typed parameters must be supplied as an object.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        if (-not $request.Contains('timeoutMs')) {
            $errorCode = 'timeout_invalid'
            $safeMessage = 'A valid timeout in milliseconds is required.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        $timeoutValue = $request['timeoutMs']
        if (-not ($timeoutValue -is [int] -or $timeoutValue -is [long]) -or [long]$timeoutValue -lt 100 -or [long]$timeoutValue -gt 300000) {
            $errorCode = 'timeout_invalid'
            $safeMessage = 'A valid timeout in milliseconds is required.'
            throw [System.ArgumentException]::new('request_rejected')
        }

        try {
            $boundParameters = ConvertTo-ValidatedParameterSet -FunctionId $functionId -Parameters $request['parameters']
        } catch {
            $parameterCode = Get-SafeErrorCode -Exception $_.Exception -DefaultCode 'parameter_invalid'
            if ($parameterCode -like 'parameter_*') {
                $errorCode = $parameterCode
                $safeMessage = 'The typed parameters did not pass validation.'
                throw [System.ArgumentException]::new('request_rejected')
            }

            throw
        }

        $invocationOutput = $null
        $capturedWarnings = @()
        try {
            $invocationOutput = & $functionId @boundParameters -WarningAction SilentlyContinue -WarningVariable +capturedWarnings -ErrorAction Stop
        } catch {
            $exceptionMessage = [string]$_.Exception.Message
            $policyCode = Get-PolicyBlockedErrorCode -Message $exceptionMessage
            $status = 'Failed'
            $data = $null
            $warnings = @()
            if ($null -ne $policyCode) {
                $errorCode = $policyCode
                $safeMessage = 'The function attempted an operation blocked by host policy.'
            } else {
                $errorCode = 'function_failed'
                $safeMessage = 'The approved PowerShell function failed. Diagnostics were redacted.'
            }
        }

        if ($status -ne 'Failed') {
            $warnings = ConvertTo-SafeWarningList -Warnings $capturedWarnings
            $outputItems = @($invocationOutput)
            $validOutput = $false
            if ($outputItems.Count -eq 1 -and $null -ne $outputItems[0]) {
                $singleOutput = $outputItems[0]
                $validOutput = ($singleOutput -is [pscustomobject]) -or ($singleOutput -is [System.Collections.IDictionary])
            }

            if (-not $validOutput) {
                $status = 'Failed'
                $errorCode = 'invalid_output'
                $safeMessage = 'The function did not return exactly one structured object.'
                $data = $null
            } else {
                $candidateData = $outputItems[0]
                try {
                    $serialized = ConvertTo-Json -InputObject $candidateData -Compress -Depth 6
                    if ([string]::IsNullOrWhiteSpace($serialized) -or -not $serialized.StartsWith('{', [System.StringComparison]::Ordinal)) {
                        throw [System.InvalidOperationException]::new('not_object')
                    }

                    $data = $candidateData
                    $status = 'Succeeded'
                    $errorCode = $null
                    $safeMessage = $null
                } catch {
                    $status = 'Failed'
                    $errorCode = 'invalid_output'
                    $safeMessage = 'The function output could not be serialized as one structured object.'
                    $data = $null
                }
            }
        }
    } catch {
        if ($status -ne 'Failed') {
            $status = 'Rejected'
            if ([string]::IsNullOrWhiteSpace($errorCode)) {
                $errorCode = 'invalid_request'
            }

            $data = $null
            $warnings = @()
        }
    }

    $stopwatch.Stop()
    $response = [ordered]@{
        schemaVersion = $script:ProtocolVersion
        correlationId = $correlationId
        status        = $status
        data          = $data
        warnings      = @($warnings)
        errorCode     = $errorCode
        safeMessage   = $safeMessage
        startedUtc    = $startedUtc
        durationMs    = [Math]::Round($stopwatch.Elapsed.TotalMilliseconds, 3)
        moduleId      = $script:ModuleId
        moduleVersion = $script:ModuleVersion
        functionId    = $responseFunctionId
    }

    Write-ProtocolResponse -Response $response
}


