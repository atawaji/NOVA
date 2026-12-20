# Feature Catalog

This catalog is the canonical feature inventory. Each numbered feature has a dedicated specification and implementation plan.

| ID | Feature | Initial priority | Notes |
|---|---|---:|---|
| F01 | Desktop shell and navigation | P0 | WinUI 3 control center |
| F02 | Assistant conversation | P0 | Text-first interaction |
| F03 | CIE language engine integration | P0 | Preserve existing engine |
| F04 | Dialogue, clarification and context | P0 | Session-isolated |
| F05 | Capability registry | P0 | Typed contracts and metadata |
| F06 | Planning and execution pipeline | P0 | Declarative plans only |
| F07 | Authorization and confirmations | P0 | Risk-based controls |
| F08 | PowerShell automation host | P0 | First-class constrained runtime |
| F09 | C# Windows integration layer | P0 | Native adapters and orchestration |
| F10 | Application launcher and catalog | P1 | Approved app resolution |
| F11 | Filesystem intelligence | P1 | Search, inspect, safe operations |
| F12 | System monitoring dashboard | P1 | Read-only status first |
| F13 | Process management | P1 | Inspect; controlled actions |
| F14 | Mathematics and calculator | P1 | Safe local computation |
| F15 | User profile and preferences | P1 | Explicit preferences |
| F16 | Conversation and persistent memory | P1 | User-visible controls |
| F17 | Vocabulary, synonyms and learning | P1 | CIE-approved learning model |
| F18 | Workflow automation | P2 | Reusable, reviewable sequences |
| F19 | Scheduler and triggers | P2 | Visible, cancellable routines |
| F20 | Voice input and speech output | P2 | Optional providers |
| F21 | Notifications and reminders | P2 | Local notification centre |
| F22 | Console / CLI | P2 | Secondary interface |
| F23 | Plugin and extension system | P3 | Permission-isolated |
| F24 | Personality and presentation | P2 | Configurable, non-deceptive |
| F25 | Theme, accessibility and layout | P1 | Keyboard-first |
| F26 | Activity, diagnostics and audit | P0 | Privacy-aware observability |
| F27 | Import/export, backup and restore | P2 | User-controlled data portability |
| F28 | Settings and configuration | P0 | Validated, versioned |
| F29 | Update and packaging | P2 | MSIX evaluation |
| F30 | Help, onboarding and capability discovery | P1 | Explain what NOVA can do |

Priority: P0 foundation; P1 first usable product; P2 expansion; P3 post-foundation extensibility. The catalog is intentionally broader than the legacy scripts; legacy-derived behaviours are mapped in `docs/LEGACY_BEHAVIOR_MAP.md`.
