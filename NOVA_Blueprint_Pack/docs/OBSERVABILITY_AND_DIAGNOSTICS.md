# Observability, Diagnostics and Activity

Use structured logs with levels, correlation IDs and module identity. The activity view should show user-visible actions and status; diagnostic logs may contain technical details but must be privacy-minimized.

Every execution record includes capability ID/version, start/end time, duration, risk tier, permission decision, confirmation reference, sanitized target summary, status and verification result. Keep separate operational logs and conversation content. Provide retention settings and exportable diagnostic bundles with preview/redaction.

Diagnostics must not execute repair commands automatically. Recommendations can be offered; changes require their own capability and authorization. Health checks should be read-only by default.

## Phase 1 implementation (2026-12-21)
`NOVA.Core.Activity.ActivityService` writes privacy-minimized JSON Lines records to `%LOCALAPPDATA%\NOVA\activity.jsonl` with correlation IDs, UTC timestamps, status/severity, actor, optional capability/target/duration and redacted metadata. `ActivityRedactor` removes secret-looking keys and token/credential patterns, replaces user-profile paths and caps text/metadata length before persistence. Retention by days and maximum entries is enforced on write; corrupt lines are skipped and repaired on the next write; concurrent writes are serialized. The Activity UI provides status filtering, refresh, export preview and redacted export. Shell start, navigation, settings save/reset and export are audited. Encrypted-at-rest storage, remote telemetry and archive import/export are not part of Phase 1.

## F03 language activity (2026-12-21)
`LanguageInterpretationService` records `language` category events (`language.interpret`, `language.session.reset`) through `IActivityService`. Records contain outcome, confidence level, dialogue move, follow-up flag, proposal presence, resolved intent id, correlation id, duration and safe reason/error type only. Raw utterance text, slot values, prompt text, target summaries derived from user content and exception messages are never persisted; tests assert the JSONL log does not contain test utterances or secret-looking input for success, timeout, failure, cancellation and over-length paths. Activity write failures are swallowed so auditing cannot break interpretation or session recovery.

## F04 dialogue/context activity (2026-12-22)
F04 adds privacy-minimized `language` events: `language.session.expired` (`reason=idleTimeout`, `idleTimeoutMs`), `language.session.abandon` (success/failure; safe `reason`/`errorType` only on failure) and `language.correct` (same outcome/confidence/move/proposal metadata as interpretation plus `hadPendingQuestion`). Correction failure/cancellation use the same safe metadata paths as interpretation. Tests assert raw utterances, slot values and exception messages never reach JSONL activity and that activity-write failures still cannot break dialogue or session recovery.

## F02 conversation privacy (2026-12-22)
`ConversationService` adds no new activity category or raw-content logging: conversation turns emit only the existing privacy-minimized `language` metadata through `LanguageInterpretationService`. Conversation history and structured action cards exist in process memory only, are bounded (default 200 entries), and are cleared on reset, expiry, recycle, cancellation, timeout and failure; no transcript/conversation database or file is written. Progress messages contain fixed safe status text and never echo raw input. Tests assert raw utterances (including multiline and injection-like text), long input and failure details never appear in activity JSONL and no conversation/transcript/memory/database files are created.

