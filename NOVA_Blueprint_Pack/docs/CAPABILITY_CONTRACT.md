# Capability Contract

Each capability is a typed operation, not a command string. Minimum metadata: stable ID, display name, version, description, category, input schema, output schema, permissions, risk tier, enabled state, implementation kind (CSharp, PowerShell, Plugin), timeout, cancellation support, idempotency, OS requirements and verification strategy.

Execution request contains capability ID/version, validated parameters, caller/session, correlation ID and approved confirmation token if required. The executor resolves the registered implementation and rejects unknown or version-mismatched capabilities.

Result contains status (Success, Partial, Failed, Cancelled, TimedOut, OutcomeUnknown), structured data, safe message, warnings, error code, duration and verification evidence. Capability implementations never decide their own authorization outcome.
