# Implementation Plan — F20: Voice Input and Speech Output

Priority: P2
Status: Not started
Specification: `docs/features/F20_voice_input_and_speech_output.md`

## Scope
Optional speech input/output that uses the same interpretation and authorization path as text.

## Delivery sequence
1. **Discovery:** inspect repository state, current APIs, OS support and dependencies. Record deviations before coding.
2. **Contracts:** define request/result DTOs, capability metadata, permission needs, error states and versioning.
3. **Core implementation:** Define provider interface; prototype offline provider; implement push-to-talk, device selection, transcript review and speech queue.
4. **Presentation/integration:** expose the feature through the relevant UI/CLI and shared application services.
5. **Hardening:** add cancellation, timeout, telemetry, recovery, privacy controls and compatibility checks.
6. **Documentation:** update user help, architecture references, feature status and any ADR.

## Tests
No-mic, noisy input, low confidence, false activation, mute, provider failure and privacy tests.

## Acceptance gate
Voice cannot bypass confirmation and recording is not continuous by default.

## Exit evidence
Attach build/test output, supported OS/runtime details, screenshots or logs where useful, security review notes, and known limitations. Do not mark complete without evidence.
