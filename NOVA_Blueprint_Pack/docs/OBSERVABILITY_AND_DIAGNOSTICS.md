# Observability, Diagnostics and Activity

Use structured logs with levels, correlation IDs and module identity. The activity view should show user-visible actions and status; diagnostic logs may contain technical details but must be privacy-minimized.

Every execution record includes capability ID/version, start/end time, duration, risk tier, permission decision, confirmation reference, sanitized target summary, status and verification result. Keep separate operational logs and conversation content. Provide retention settings and exportable diagnostic bundles with preview/redaction.

Diagnostics must not execute repair commands automatically. Recommendations can be offered; changes require their own capability and authorization. Health checks should be read-only by default.
