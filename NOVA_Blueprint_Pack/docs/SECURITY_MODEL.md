# Security Model

## Threat model
NOVA can read user data and initiate local actions. Risks include ambiguous language, prompt injection in documents, malicious plugins/scripts, accidental destructive actions, privilege escalation, path confusion, command injection, sensitive logging, and compromised dependencies.

## Core rule
Natural-language input is untrusted data. CIE interpretation is not authorization. An intent or plan never carries execution permission by itself.

## Risk tiers
- Read-only: query approved system/app/file metadata. Execute after policy check.
- Low-impact write: create a file in a user-selected location or change a reversible preference. Preview and validate.
- Moderate: move/rename files, modify app settings, terminate a user process. Confirm scope and provide recovery where feasible.
- High-impact: bulk changes, deletion, registry changes, scheduled tasks, system configuration. Require exact preview and explicit confirmation.
- Restricted: security controls, credential stores, protected system areas, remote administration or elevation. Disabled by default or excluded from initial releases; require separate security design.

## Required controls
Least privilege; explicit capability allow-list; typed inputs; path canonicalization; allow-listed module/function; no dynamic command construction; timeouts; cancellation; output validation; audit log; user confirmation; rollback where possible; dependency integrity; safe defaults.

## PowerShell-specific controls
- Never accept arbitrary script blocks or command strings from the assistant/user for execution.
- Only load approved modules from controlled paths.
- Validate module and function identity before invocation.
- Use constrained parameter sets and typed input objects.
- Disable profile loading and avoid inherited interactive state.
- Do not rely on execution policy alone as a security boundary.
- Block unapproved child processes, network access and filesystem writes at capability-policy level.
- Do not expose credentials or tokens in script parameters, transcript logs or environment variables.
- Treat script output and errors as untrusted; validate and redact.

## Consent
Confirmation must name the action, target, scope, consequences and whether it is reversible. No vague “continue?” prompts for high-impact actions. Confirmation expires and is bound to the exact plan hash/parameters.

## Audit
Record correlation ID, capability ID/version, timestamp, actor/session, permission decision, target summary, result status, duration and verification. Do not log full file contents, passwords, tokens or unnecessary conversation text.

## Recovery
Cancellation is cooperative where possible. On timeout, stop the worker and mark outcome uncertain if side effects may have occurred. Never blindly retry non-idempotent actions. Offer reconciliation/verification before retry.
