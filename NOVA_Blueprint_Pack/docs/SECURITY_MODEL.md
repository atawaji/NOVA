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

## Phase 0 security baseline and review (2026-12-20)
No unresolved critical security design issue was identified for the Phase 0 baseline. Evidence reviewed in `docs/PHASE_0_REVIEW.md`:

- **NLP/execution separation (Spike C, architecture tests):** language contracts and `NOVA.Language` reference no automation/process assembly and expose no execution-named member; sessions are isolated; the CIE plan is `PlanProposal` marked unverified and never carries authority.
- **Capability boundary (Spike D, 17 tests):** unknown/disabled/empty/oversized/malformed plans and mismatched capability definitions are rejected; authorization is deny-by-default and rechecked at execution; confirmation is bound to the exact canonical plan hash and principal, single-use and expiring, so changed/replayed/expired/unconfirmed writes never reach the mock store; cancellation before commit leaves the store unchanged; 36 audit events contained no parameter content.
- **PowerShell boundary (Spike A, 11 Pester tests):** raw command fields, unapproved functions, invalid typed input, malformed JSON, oversized/malformed traffic and module hash mismatch are rejected; no network listener; timeout/cancellation terminates and recycles the worker. The process boundary is not a sandbox; F08 must add constrained environment/path, child-process and network policy, pool/queue limits and host-side output validation.
- **Persistence (Spike E, 18 tests):** parameterized SQL only, escaped `LIKE` wildcards, transactional migrations, rollback on failure, fail-closed rejection of corrupt files and future/negative schema versions before file modification, verified backup/restore that leaves the destination untouched on corrupt/future backups. F27 must add lifecycle locking, restore conflict preview and explicit consent, and an encryption-at-rest plan (not provided by the spike).
- **Packaging/supply chain:** NuGet versions centrally pinned; CIE unmodified; pack SHA-256 verified; MSIX produced unsigned. F29 must add signing, symbol packaging prerequisites, clean-VM install/update recovery and packaged worker runtime validation.

Remaining controls are feature delivery requirements tracked in F08/F27/F29/F26/F07, not unresolved Phase 0 design blockers. No production user data, secrets or telemetry are processed by the Phase 0 spikes; follow-up privacy/retention rules are required when production logging and storage exist.

## F17 vocabulary learning controls (2026-12-22)
- **Untrusted phrase text:** phrase input is normalized (trim/collapse whitespace, lowercase), length-limited to 200 characters, validated as non-empty, stored as parameterized SQLite values and treated as literal lookup data only. It is never interpolated into plans, commands, scripts or activity metadata; a poisoning/regression test confirms injection-like phrase text does not appear in generated plan capabilities/parameters or activity output.
- **Review gate:** only `Approved` phrases can influence recognition. `Suggested`, `Observed`, `Rejected` and forgotten phrases have no effect; repeated corrections promote at most to `Observed` and never auto-approve; rejected phrases stay rejected across repeated corrections unless explicitly approved again; an approved mapping changed to a different intent is demoted until re-approved. The recognition bridge only assists otherwise-unknown utterances and never overrides existing interpretations, questions, negations, past-tense or conditional signals.
- **No execution path:** learning contracts expose no execution-named members or OS/process references; `NOVA.Language` is the only project referencing CIE; `NOVA.Core.Learning` and `AssistantPage` have no process/PowerShell/execution path, and learned phrases can only propose declarative plans (still labeled NOT executed, unverified and subject to future authorization) or return text-only clarification prompts. Architecture tests enforce these boundaries.
- **Fail-closed storage:** corrupt databases and unsupported/future schema versions are rejected without loading; active in-memory learning is cleared and no learned phrases remain active. Persistence failures keep the change in memory only with an explicit warning, and activity-write failures cannot break learning.
- **Privacy:** activity category `learning` records only counts, intent ids, states, observation counts, phrase lengths, timestamps/schema versions and safe error/type metadata; raw phrase text and correction inputs are never logged. The local SQLite database is unencrypted and holds phrase mappings/correction evidence only; encryption at rest and retention/export controls remain later hardening ownership (F27/F29).

## F05 capability registry controls (2026-12-22)
- **Metadata only, fail closed:** the registry resolves declarative descriptors only and exposes no execution-named contract member, process API or adapter binding. Unknown, disabled, version-mismatched, incompatible or dependency-unavailable capabilities never resolve to a descriptor. `Restricted` descriptors must be disabled; every non-read-only descriptor must declare confirmation required.
- **Strict manifest validation:** manifests are size/count bounded, strict UTF-8 JSON with schema `"1"` and unknown fields/comments/trailing commas/numeric enums rejected; identifiers and permissions must match lowercase dot-separated patterns; implementation references must be safe logical identifiers and never paths, commands or `..` traversal; field content is length/control-character checked. Reparse-point files are rejected. Duplicate IDs are rejected within and across manifests and against built-ins, so a manifest can never override built-in metadata; dependency references must exist and be acyclic. Each manifest is accepted or rejected atomically and diagnostics never echo raw manifest content.
- **No execution authority:** loading manifests cannot execute code or grant permission; future plans still require F06 preflight and F07 deny-by-default authorization and exact-plan confirmation. Registry activity metadata carries counts, safe codes/source names and validated capability IDs only; raw values and user paths are never logged.
- **Validation order:** `Resolve` checks registration, requested version, enabled state, runtime compatibility (platform, minimum OS version, process architecture) and recursive dependency availability; incompatible runtime hosts (e.g. non-Windows or unknown architecture on the validated host) yield `Incompatible`. The initial validated compatibility matrix remains Windows x64 build `10.0.26300`; `10.0.17763` is a declared metadata floor, not a tested host. Manifests are unsigned in F05; signature/trust policy belongs to F23.

## F06 planning and execution controls (2026-12-23)
- **Preflight before execution:** `PlanPreflightValidator` resolves every step against the live registry and rejects unsupported schema, empty/oversized plans (max 16 steps), invalid/duplicate/missing step IDs, unknown/disabled/incompatible/version-mismatched/`Restricted` capabilities, invalid/unknown/missing/out-of-range parameters and unknown/duplicate/cyclic dependencies. Diagnostics use bounded safe issue codes with generic messages and never echo raw parameter values or untrusted identifiers.
- **Canonical exact-plan binding:** validated plans carry immutable descriptor snapshots, per-step definition hashes and a tagged ordinal-sorted SHA-256 plan hash. `PlanExecutor` revalidates the plan hash, descriptors and live registry definitions before authorization and again after authorization, so a changed capability definition or tampered plan is rejected (`Rejected`) before any implementation lookup.
- **Fail-closed authorization gate:** execution requires an `IPlanAuthorizer` decision bound to the exact validated plan. The default production `DenyAllPlanAuthorizer` returns `authorization_policy_unavailable`; throwing or null decisions fail closed; cancellation before or during authorization stops with no steps. F07 owns real policy, permission storage and single-use exact-plan confirmation tokens; F06 never treats language output or UI inspection as approval.
- **Implementation gating and ordering:** all steps' implementations must be bound for the exact capability ID/version before the first step runs (`implementation_unavailable` otherwise). Steps execute in the validated dependency order and fail fast; there are no automatic retries.
- **Timeout, cancellation, unknown outcome and idempotency:** per-step timeouts come from the capability descriptor (30 s default, 300 s max). Cooperative cancellation is honored between and during steps. Non-idempotent timeouts, cancellations, exceptions, missing/invalid results and reported unknown outcomes produce `OutcomeUnknown` with `IsRetrySafe=false`; equivalent idempotent cases report `TimedOut`/`Cancelled`/`Failed`. Known non-idempotent failure remains retry-safe; successful non-idempotent completion makes the plan retry-unsafe.
- **Verification and privacy:** the default verifier checks declared output names, types, consistency and string length; verification failure exposes no outputs and marks the step `VerificationFailed`. Progress and activity metadata contain plan hashes, step order, capability IDs, status and safe codes only; activity/progress failures are isolated and cannot change execution results. Production composition binds no implementations yet (F08/F09), so no real capability can execute.
