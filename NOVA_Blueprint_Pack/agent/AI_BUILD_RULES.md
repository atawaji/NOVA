# AI Agent Build Rules — Mandatory

## Before changing code
1. Read the root `PROGRESS.md` (phase milestones, feature tracker, current slice and gates).
2. Read this file and the root `README.md`.
3. Read `docs/PRODUCT_CHARTER.md`, `docs/HYBRID_ARCHITECTURE.md`, and `docs/SECURITY_MODEL.md`.
4. Read the specific feature specification and its matching plan in `plans/`.
5. Inspect the current repository and actual source. Never assume the repository matches this blueprint.
6. Check open decisions in `docs/DECISION_REGISTER.md`.

## Implementation rules
- Do not silently change approved architecture, language ownership, public contracts, data formats, or safety classifications.
- C# is the host/control plane. PowerShell is a first-class automation plane, not a generic shell escape hatch.
- PowerShell scripts must be packaged as reviewed modules/resources, called through the NOVA PowerShell Host, parameterized with typed values, and executed under explicit policy.
- Never concatenate user text into a PowerShell command string. Never execute a command produced directly by NLP.
- CIE returns declarative interpretations/plans only. It does not receive OS execution authority.
- Every capability declares schema, permissions, risk, timeout, cancellation behaviour, audit fields, and verification strategy.
- Default to least privilege and no elevation. Elevated operations require a separate, explicit user flow and must not be smuggled through a child process.
- No hidden persistence, surveillance, credential collection, destructive actions, or self-modifying executable code.
- Avoid network dependencies for core operation. Any network feature must be optional, disclosed, and disabled by default where appropriate.
- Prefer small, reviewable changes. Do not rewrite unrelated modules.

## Required work cycle
1. State the feature slice and acceptance criteria in the task notes.
2. Inspect dependencies and existing behaviour.
3. Implement contracts before adapters where appropriate.
4. Add unit tests, integration tests, failure tests, and permission tests.
5. Run formatting, build, and relevant test suites.
6. Update docs, feature status, decision register if needed, and the root `PROGRESS.md` (snapshot, feature table, phase checklists, evidence log) before committing.
7. Report exact files changed, commands/tests run, outcomes, limitations, and remaining work.

## Completion gate
A feature is not complete because code compiles. It is complete only when acceptance criteria pass, tests cover normal and failure paths, permissions are enforced, logs are useful but privacy-safe, docs match reality, and rollback/recovery behaviour is defined.

## Documentation upkeep
If implementation diverges from this blueprint, update the relevant spec and plan in the same change. Mark proposals as proposals and verified behaviour as verified. Never fabricate test results or claim a Windows integration was exercised on a machine where it was not.
