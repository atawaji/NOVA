@{
    RootModule        = 'NovaSpikeModule.psm1'
    ModuleVersion     = '1.0.0'
    GUID              = '6f2f6d7e-5a5a-4a5e-9a72-2f0b1c5a7d10'
    Author            = 'NOVA'
    CompanyName       = 'NOVA'
    Copyright         = 'NOVA Phase 0 spike'
    Description       = 'Harmless allowlisted functions used to validate the NOVA PowerShell host protocol.'
    PowerShellVersion = '7.4'
    FunctionsToExport = @('Get-NovaSpikeEcho', 'Test-NovaSpikeSlow', 'Test-NovaSpikeFailure')
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @()
}
