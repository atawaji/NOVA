# Product Charter

## Purpose
NOVA (Native Operating-system Versatile Assistant) is a desktop control and assistance environment that translates natural language and direct UI input into safe, observable Windows workflows. It combines a conversational interface, deterministic language understanding, native desktop integration, and scriptable automation.

## Product character
NOVA should feel responsive, capable, configurable, and personable without claiming sentience. Personality is a configurable presentation layer. Any simulated mood or affect is a transparent UI/conversation state, never evidence of actual feelings or a reason to pressure a user.

## Primary user outcomes
- Ask for information about the local machine and supported applications.
- Launch and manage approved applications.
- Find, inspect, organize, and operate on user-authorized files.
- Create repeatable workflows and scheduled routines.
- Use natural language, GUI controls, CLI, and optional voice input.
- Learn aliases and preferences through explicit user approval.
- Understand what NOVA did, why it did it, and how to undo supported actions.

## Product principles
Native Windows first; hybrid C#/PowerShell by design; offline-first; deterministic where possible; extensible; accessible; auditable; recoverable; least privilege; user-controlled memory; explicit consent for consequential actions.

## Non-goals for initial releases
- Unrestricted autonomous control of the machine.
- A general-purpose remote administration or covert monitoring tool.
- Arbitrary code execution from chat.
- Mandatory cloud AI, account, or network access.
- Self-modifying executable source code.
- Claiming human consciousness or emotions.

## Platforms
Windows 11 is the primary target. Windows 10 support is a compatibility decision that must be tested against supported editions, SDK/runtime requirements, and Microsoft lifecycle policy before being promised. Architecture must isolate OS-specific adapters.

## Release definition
NOVA 0.1 is a usable local desktop shell with CIE integration, capability registry, safe execution pipeline, a small set of read-only and low-risk capabilities, activity history, and the hybrid PowerShell host. Later releases expand automation, memory, voice, plugins, and packaging.
