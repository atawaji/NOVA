# Custom Intent Engine (CIE) Integration Specification

## Preserve the existing engine
The supplied `Custom_Intent_Engine_Fixed.zip` describes a deterministic .NET engine that normalizes text, tokenizes, extracts entities, recognizes/scorers intents, manages dialogue and returns declarative plans. It explicitly does not execute OS actions. This is the desired separation.

## Known public surface from supplied README
`IIntentEngine` creates isolated conversation sessions, interprets input, registers intents/entity types, adds synonyms, exposes options/intents/learning/diagnostics. Outcomes include Unknown, Recognized, NeedsClarification, NeedsDisambiguation, ReadyForPlanning and Rejected.

## Integration pattern
NOVA.Language references CIE contracts through a thin adapter. The adapter converts NOVA conversation requests into CIE calls and maps results into NOVA `InterpretationEnvelope`. The CIE plan is treated as a proposal. NOVA validates capability IDs, parameter schemas, permissions, risk, target scope and confirmation requirements before execution.

## Required audit before integration
- Inspect actual source, project targets, package references and tests.
- Verify public API against compiled implementation; README is not sufficient.
- Identify whether archive targets .NET 8 and assess multi-targeting or upgrade path.
- Review session isolation and concurrency tests.
- Review JSON configuration loading and all-or-nothing behaviour.
- Review learning store states: Suggested, Observed, Approved, Rejected.
- Review pattern grammar and entity validation.
- Establish baseline build/test results on the actual development machine.

## Non-goals
Do not fork or rewrite the NLP engine as the first step. Do not add Windows API or PowerShell execution into CIE. Do not let learned phrases automatically gain privileges.

## Acceptance
A NOVA integration test sends text through CIE, obtains a typed interpretation, handles clarification/disambiguation, produces a declarative plan, and proves no OS action occurs until the NOVA authorization/execution pipeline is explicitly invoked.
