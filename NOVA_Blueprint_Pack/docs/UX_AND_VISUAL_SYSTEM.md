# UX and Visual System

## Experience model
NOVA is a desktop control center, not only a chat window. Assistant conversation is central but sits alongside system status, capabilities, workflows, files, applications, activity and settings.

## Navigation
Dashboard; Assistant; Console; Automation; System; Files; Applications; Capabilities; Plugins; Activity; Settings; Help.

## Visual direction
Dark futuristic interface with restrained glass-like surfaces and cyan/blue accents. Initial tokens: background `#10141F`, panel `#182438`, primary `#168BFF`, accent `#27D9E8`. Prioritize contrast and clarity over decorative effects.

## Interaction rules
Every running operation shows what is happening, the capability used, progress where available, and a cancel control. Confirmations show target and consequences. Results distinguish success, partial success, failure and uncertain outcome. Provide undo when genuinely supported.

## Accessibility
Keyboard navigation, visible focus, screen-reader labels, scalable text, high-contrast support, reduced-motion mode and no information conveyed by colour alone. Animation must never block task completion.

## Phase 1 implementation (2026-12-21)
The shell uses standard WinUI `NavigationView` groups for all 12 routes, `ScrollViewer` content pages, visible InfoBar feedback, theme selection (system/light/dark), automation names on interactive controls and a persisted reduced-motion preference. No custom decorative animation is present yet. A `winapp ui` UI Automation walkthrough on the validated host verified keyboard Tab/arrow/Enter traversal and activation for all 12 routes, Back navigation, accessible names for navigation/controls/cards/export dialog, responsive compact pane and keyboard pane toggle at 900x600 and 520x500, and reduced-motion toggle persistence. A human Narrator session remains recommended when future visual changes land.

## F04 dialogue/context presentation (2026-12-22)
`AssistantPage` distinguishes clarification/disambiguation prompts, typed-slot validation errors and declarative proposals labeled NOT executed using visible text plus polite live-region updates (outcome, prompt and session status). Accessible controls provide `Interpret request`, `Interpret text as an explicit correction`, `Abandon pending clarification` (enabled only while a pending question exists and a request is not busy), and `Reset conversation session`. Status copy explains idle context expiry, abandoned clarification, expired/reset context and safe failure states without relying on colour alone. UI Automation verified the clarify, abandon, fresh-request, invalid-slot validation, valid retry, correction and reset flows.

## F02 conversation presentation (2026-12-22)
`AssistantPage` is a text-first conversation surface with a scrollable history region, multiline message composer, Send, Cancel, Correct request, Abandon clarification and Reset session controls, an indeterminate progress bar with polite live status, and an InfoBar for feedback/failures. History entries render distinct role labels and automation names: user messages (`You` or `You (explicit correction)`), assistant text replies (`NOVA reply — text reply only`) and session notices. Proposed operations render as separate bordered cards labeled `Proposed operation — NOT executed` with step capability ids, parameters, dependencies, language-configuration claims marked untrusted, missing information/warnings, and a closing NOT-executed notice; they carry no approval/execute action. History is bounded by an inner `ScrollViewer`, the page scrolls for narrow/short windows, and empty input is rejected with focus returned to the composer. UI Automation verified accessible names/groups, empty-input message, clarification text-only reply, NOT-executed action card, abandon notice, explicit correction card, reset and history retention across route navigation.


## F17 vocabulary learning presentation (2026-12-22)
`AssistantPage` includes a "Vocabulary learning" card below the conversation surface with a polite live-region status line (approved/awaiting-review/rejected counts), an accessible target-intent ComboBox, phrase input (`MaxLength=200`), `Record suggestion` and `Learn last correction` buttons, and a review queue rendered as rows showing the exact phrase mapping, state, observation count, confidence and explicit state-effect copy. Each row provides accessible `Approve learned phrase ...`, `Reject learned phrase ...` and `Forget learned phrase ...` buttons; Approve is disabled for already-approved phrases and Reject is disabled for already-rejected phrases. Safe feedback explains that only approved phrases may influence recognition, that rejected phrases stay rejected unless explicitly approved again, and that changes are in memory only when the database could not be saved; load failures show a warning InfoBar and state that no learned phrases are active. Empty/whitespace phrase input is rejected with focus returned to the phrase box. UI Automation verified record suggestion, unapproved no-effect, approve/recognize, reject, forget, explicit-correction learning, restart persistence and corrupt-database safe failure.

## Capability browser (F05, 2026-12-22)
`CapabilitiesPage` is a read-only metadata browser for the `capabilities` route. It shows a summary line (registered/enabled-compatible/incompatible/disabled counts and manifest folder), a filter box (name, ID, category, permission, risk, implementation reference/source/dependencies), a `Reload manifests` action, a diagnostics InfoBar and issue card when manifests were rejected or warnings exist, and one card per capability with display name, ID/version/category/status, description, risk/confirmation/idempotency/cancellation/timeout, permissions, implementation kind and logical reference explicitly marked metadata-only, compatibility, dependencies, verification strategy, input/output schemas, source and any resolution message. Status is conveyed with text labels (not colour alone), interactive controls have AutomationProperties names and cards expose descriptive accessible names. The page never executes or binds a capability implementation.

## Assistant personality
Allow user-selected tone and concise/verbose modes. Simulated affect may influence phrasing and visual indicators but cannot claim consciousness, emotional injury or dependence. Never guilt or pressure the user to continue interacting.
