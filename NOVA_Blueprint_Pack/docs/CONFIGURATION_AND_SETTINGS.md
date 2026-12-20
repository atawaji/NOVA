# Configuration and Settings

Configuration is versioned, validated and layered: built-in defaults, machine/user settings, approved feature configuration and per-session overrides. Never load executable code from ordinary settings files.

Expose settings for startup, theme, language, voice, privacy, memory, notifications, PowerShell policy, enabled capabilities and data retention. Security-sensitive settings require clear explanations and may not weaken mandatory platform controls.

Support import/export with schema version, validation report and preview. Invalid configuration fails safely and preserves the last known good configuration. Avoid storing secrets in plaintext configuration.
