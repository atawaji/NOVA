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


## Assistant personality
Allow user-selected tone and concise/verbose modes. Simulated affect may influence phrasing and visual indicators but cannot claim consciousness, emotional injury or dependence. Never guilt or pressure the user to continue interacting.
