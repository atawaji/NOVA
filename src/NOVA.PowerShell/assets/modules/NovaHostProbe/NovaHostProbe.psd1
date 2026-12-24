@{
    RootModule        = 'NovaHostProbe.psm1'
    ModuleVersion     = '1.0.0'
    GUID              = '3f6e3f8d-5c7f-4b2e-9d13-6f8a24c1b7e2'
    Author            = 'NOVA'
    CompanyName       = 'NOVA'
    Copyright         = 'NOVA'
    Description       = 'Reviewed host self-test functions that perform no system side effects.'
    PowerShellVersion = '7.4'
    FunctionsToExport = @(
        'Get-NovaHostProbeEcho',
        'Test-NovaHostProbeDelay',
        'Test-NovaHostProbeFailure',
        'Test-NovaHostProbeInvalidOutput',
        'Write-NovaHostProbeStream',
        'Test-NovaHostProbeEnvironment'
    )
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @()
}

