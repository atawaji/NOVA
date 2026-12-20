# Workflow Automation

A workflow is a versioned graph or ordered list of typed capability steps, with inputs, dependencies, conditions, error policy and outputs. Workflows are composed from registered capabilities; they do not contain arbitrary shell strings.

Builder flow: choose trigger, add steps, configure typed inputs, validate dependencies, preview permissions/risk, test with dry-run where supported, save, enable. Each run receives a correlation ID and records per-step results.

Support cancellation, bounded retries only for idempotent steps, timeout, failure branches, and recovery checkpoints. Destructive workflows require preview and explicit enablement. A workflow cannot silently elevate privileges or bypass per-capability authorization.
