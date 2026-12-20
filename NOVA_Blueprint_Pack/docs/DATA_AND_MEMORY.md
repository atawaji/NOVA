# Data, Persistence and Memory

## Storage
SQLite is the default local database for settings, conversation metadata, approved vocabulary, workflow definitions, capability state and execution history. Use versioned migrations and repository abstractions.

## Data groups
- Preferences: theme, launch behaviour, accessibility and user-approved defaults.
- Conversation data: messages, session metadata and context summaries.
- Memory: explicit facts/preferences approved for future use, with source and timestamp.
- Vocabulary: aliases, synonyms, approved corrections and intent configuration.
- Automation: workflows, schedules, triggers and run records.
- Audit: action metadata and permission decisions, minimized for privacy.

## Memory policy
Memory is user-controlled, inspectable, editable and clearable. Distinguish transient session context from persistent memory. Never infer sensitive traits for storage. Do not store secrets, authentication tokens or full file contents as memory. Ask before saving personal preferences or durable facts unless the user has explicitly enabled a narrow memory rule.

## Data lifecycle
Provide export, backup, restore and deletion controls. Explain that clearing a conversation does not necessarily erase separately exported backups. Encrypt sensitive data at rest only where key management is sound; do not invent custom cryptography.

## Schema evolution
Use migration IDs, backups before destructive migrations, transaction-safe upgrades and downgrade/recovery documentation. Keep configuration files schema-versioned and reject unsupported future versions rather than silently corrupting them.
