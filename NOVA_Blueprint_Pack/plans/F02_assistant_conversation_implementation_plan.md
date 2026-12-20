# Implementation Plan — F02: Assistant Conversation

Priority: P0
Status: Not started
Specification: `docs/features/F02_assistant_conversation.md`

## Scope
Text-first conversation surface with session history, input composer, streaming/progress status, cancellation and structured action cards.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Create conversation models/repository, message composer, session service, interpretation status panel and response renderer. Connect to CIE only through F03/F04.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
Message persistence tests, long-input tests, cancellation, empty input, multiline and UI accessibility.

## Acceptance gate
Conversation works offline and clearly distinguishes text replies from proposed operations.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
