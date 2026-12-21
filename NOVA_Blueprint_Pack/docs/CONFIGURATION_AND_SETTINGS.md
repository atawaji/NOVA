# Configuration and Settings

Configuration is versioned, validated and layered: built-in defaults, machine/user settings, approved feature configuration and per-session overrides. Never load executable code from ordinary settings files.

Expose settings for startup, theme, language, voice, privacy, memory, notifications, PowerShell policy, enabled capabilities and data retention. Security-sensitive settings require clear explanations and may not weaken mandatory platform controls.

Support import/export with schema version, validation report and preview. Invalid configuration fails safely and preserves the last known good configuration. Avoid storing secrets in plaintext configuration.

## Phase 1 implementation (2026-12-21)
`NOVA.Core.Settings.SettingsService` implements schema v1 defaults, a validated JSON user layer at `%LOCALAPPDATA%\NOVA\settings\settings.json`, a last-known-good backup (`settings.last-good.json`), atomic replacement, validation rollback, serialized read-modify-write updates and reset. Future or invalid primary files fall back to the backup or built-in defaults without loading executable content. `MandatorySecurityPolicy` keeps confirmation-required, no-elevation and no-raw-shell as constants that are not represented in settings JSON and cannot be weakened by unknown JSON properties. Machine/feature/session override layers, settings import/export and settings for future features (voice, memory, notifications, PowerShell policy) are deferred to later features/F27.

