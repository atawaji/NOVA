# Feature Traceability Matrix

Every feature ID in `docs/FEATURE_CATALOG.md` maps to one specification under `docs/features/` and one implementation plan under `plans/`. Tests should use the same feature ID in test names or test metadata where practical.

| Feature group | IDs | Required common gates |
|---|---|---|
| Foundation | F01, F26, F28 | build, UI, logging, migrations |
| Language | F02, F03, F04, F17 | session isolation, clarification, no side effects |
| Execution | F05, F06, F07, F08, F09 | schema, policy, cancellation, audit |
| Windows | F10, F11, F12, F13, F14 | OS integration, scope, failure tests |
| Personalization | F15, F16, F24, F25, F30 | consent, privacy, accessibility |
| Automation | F18, F19, F21, F22 | reauthorization, cancellation, idempotency |
| Expansion | F20, F23, F27, F29 | consent, isolation, recovery, packaging |

A feature cannot be marked Done until its spec, plan, implementation, tests, docs and acceptance evidence agree.
