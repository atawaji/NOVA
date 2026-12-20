# PowerShell Engineering Standard

## Role
PowerShell is a supported first-class implementation language for NOVA automation capabilities and Windows operations. It is not a fallback for poorly designed C# code and not an unrestricted command channel.

## Authoring conventions
Use advanced functions with `[CmdletBinding()]`, explicit `[Parameter(Mandatory=...)]` declarations, validated types/ranges, `SupportsShouldProcess` for mutations, consistent approved verbs, strict mode, terminating-error handling where appropriate, and structured output objects. Avoid aliases, global variables, implicit current-directory assumptions and interactive prompts.

## Module design
One domain per module. Keep functions small and composable. Module import must have no side effects. Export only documented functions. Declare compatible PowerShell versions and required modules. Pin or validate dependencies.

## Input/output
Inputs arrive as validated parameters/DTOs. Outputs use a documented schema with `schemaVersion`, `correlationId`, `success`, `data`, `warnings` and `error`. Do not return formatted tables as the machine contract. Use `Write-Information`/structured diagnostics for supplemental messages.

## Testing
Pester tests cover valid input, invalid input, permission-denied cases, path edge cases, error paths, cancellation/timeout expectations, idempotency and output schema. Static analysis uses PSScriptAnalyzer. Test on each supported Windows/PowerShell version.

## Safety
No `Invoke-Expression`; no eval of user text; no string interpolation into command invocations; no broad recursive deletion; no hidden downloads; no credential dumping; no disabling security protections; no silent elevation. Any network access must be a separately specified capability.

## Packaging
Ship signed or integrity-verified module files where feasible. Store modules under NOVA-controlled directories. Record module version and hash in capability metadata. Updating a module requires compatibility checks and test suite execution.
