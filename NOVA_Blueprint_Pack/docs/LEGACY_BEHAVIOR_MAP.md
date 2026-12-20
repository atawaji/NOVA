# Legacy Behaviour Map — Preliminary

Sources inspected at high level: `Bot.bat`, `Bot2.bat`, and the README/project layout of `Custom_Intent_Engine_Fixed.zip`. This is a feature-seeding map, not a line-by-line audit.

## Behaviours identified in batch scripts
- Console startup/loading animation and status messages -> F01 onboarding/startup status.
- Greeting, hello/hi, repeat response -> F02 conversation and response policies.
- Name capture/change and remembered favourite video -> F15 preferences and F16 explicit memory.
- Unknown phrase capture and proposed new response -> F17 vocabulary/learning; redesign as review/approval, never append executable batch code.
- Math input -> F14 calculator; replace `set /a` limitations with typed safe parser.
- Humour and conversational responses -> F24 personality/response library.
- Identity explanation -> F24 transparent assistant identity.
- Exit/bye -> application lifecycle and session close.
- Console colour selection -> F25 theme preferences.
- Embedded command prompt loop -> F22 controlled CLI; never expose unrestricted shell as assistant execution.
- Speech synthesis via VBScript/SAPI -> F20 speech output through managed provider interface.
- Browser/game launch prompt -> F10 approved application/URL launching with explicit allow-list and confirmation policy.
- VBS existence checks and file deletion -> F11 file inspection and safe file operations; no arbitrary deletion.
- Science/physics and named topic response branches -> F30 help/knowledge content or pluggable local knowledge packs; do not assume all hard-coded branches are authoritative.
- Hidden/obfuscated labels and long incremental text output -> review individually; do not preserve obfuscation or misleading fake progress.

## Known technical problems to redesign
- Self-modifying batch code writes labels/responses into its own file.
- User text is used in command/label construction.
- Direct shell command loop has no capability authorization boundary.
- `set /a` is not a general math parser.
- Fixed paths/user names and assumed files make behaviour machine-specific.
- Fake progress and repeated `ping` delays do not reflect actual initialization.
- Voice/browser actions lack modern consent, provider and failure handling.

## Next audit step
Build a line-by-line inventory of every label, branch, side effect, hard-coded path, external executable, URL, and generated file in both BAT files. Assign each to Keep, Redesign, Replace, or Retire and attach a regression test or explicit reason for retirement.
