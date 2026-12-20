# Legacy Behaviour Map — Static Audit

**Status:** Complete for Phase 0 milestone 0.4 — static inspection only. The legacy
scripts were **not executed**; no generated `.vbs` file or embedded command was run.

**Sources:** `_LEGACY/Bot.bat` and `_LEGACY/Bot2.bat` in this repository. This document
supersedes the earlier preliminary behaviour map.

## 1. Scope, method, fingerprints and limits

### 1.1 Exact source fingerprints

| File | Lines | Bytes | SHA-256 |
|---|---:|---:|---|
| `_LEGACY/Bot.bat` | 578 | 12,483 | `1d306224db5f87e6a1e456ecb90490950004f298f836d9864b75e9231259a07f` |
| `_LEGACY/Bot2.bat` | 1,496 | 35,478 | `bc8cef4a081a97899b02bd53136179a714c74f7ced26fc6ade3202617be452b6` |

### 1.2 Method

- Read both files line-by-line with line numbers and extracted every label, label span,
  branch (`if`/`goto`/`call`), input statement (`set /p`), variable mutation, append
  redirection, external command and hard-coded resource.
- Built the complete label inventory, checked every literal `goto`/`if ... goto` target
  against the label set (case-insensitive), and recorded every missing or duplicate label.
- Compared the two scripts: lines **1-292 are identical** in both files.
- Ran whole-word static scans for common external tools (`powershell`, `pwsh`, `reg`,
  `schtasks`, `wmic`, `sc`, `net`, `curl`, `bitsadmin`, `robocopy`, `xcopy`, `copy`,
  `move`, `mkdir`, `rmdir`, `taskkill`, `cscript`, `wscript`, `mshta`, `rundll32`,
  `certutil`, `ftp`, `telnet`, `wget`, `choice`, `timeout`, `findstr`, `attrib`, `icacls`,
  `takeown`, `runas`). Only the word `COPY` inside an echo sentence and `WScript` inside
  an echoed generated-script line matched; no direct invocation of those tools was found
  in the BAT source.
- Counted side-effect statements per file and per label span.

### 1.3 Limits

- **Static only.** Batch parsing is subtle (expansion order, duplicate labels, malformed
  syntax, `goto` to missing labels, file-association behavior for `.vbs`, and console
  state). No runtime behavior is asserted beyond what the source plainly shows; items
  needing runtime confirmation are called out as defects/risks, not measured outcomes.
- No legacy script, generated `.vbs`, browser URL, or embedded shell command was executed
  during this audit. Test results for NOVA/CIE are unchanged by this document.
- The machine-specific `cmd.exe` `AutoRun` anomaly seen during CIE baseline auditing is
  unrelated and was not investigated or altered.

### 1.4 Inventory totals

| Metric | `Bot.bat` | `Bot2.bat` |
|---|---:|---:|
| Label occurrences / unique case-insensitive keys | 45 / 43 | 107 / 103 |
| Duplicate label keys | `hello` (331, 372), `CMD`/`cmd` (567, 574) | `joj` (884, 931), `d` (907, 1034), `h` (999, 1012), `CMD`/`cmd` (1485, 1492) |
| `ping localhost` calls | 18 (all startup) | 194 (18 startup, 64 `Hidden`, 112 `physics`) |
| `del` commands | 0 | 21 |
| `start` commands | 0 | 14 (13 `.vbs` files plus one URL) |
| `set /p` input prompts | 14 | 22 |
| `>>` append lines | 4 | 54 |
| `color` commands | 17 | 35 |
| `pause` commands | 1 | 23 |
| Literal missing branch targets | 2 (`goto Type Something`) | 3 (`goto Type Something` x2, `goto k`) |
| Files written | 2 (`unkown.txt`, self-modified `%~F0`) | 15 (log, self-modified `%~F0`, 13 `.vbs`) |

### 1.5 Corrections to the preliminary map

The earlier preliminary map guessed at content that the source does not contain:

- `Bot2.bat :physics` (1066-1405) contains **no science or physics content**. It is a
  112-`ping` typewriter spelling out "Unfortunately vbs does not exist on your computer
  or it is located in the wrong spot..." and then returns to the hidden menu.
- No direct registry, scheduled-task, service, PowerShell, WMI, or remote-download
  command was found in either BAT source.
- The actual high-impact behaviors are the unrestricted command loop (`:CMD`/`:cmd`),
  dynamic label dispatch and unquoted variable expansion, self-modification of the
  running batch file, fixed-name file deletion in the current directory, generated
  WSH/SAPI `.vbs` files, and one hard-coded browser URL.
- Hidden features are reached not only through typing `hacker` at the name prompt in
  `Bot2.bat`; any label can also be invoked through the primary dynamic `call` dispatch.

## 2. Critical findings (severity ordered)

1. **Unrestricted command shell (critical).** `Bot.bat` 567-578 (`:CMD`, `:cmd`) and
   `Bot2.bat` 1485-1496 (`:CMD`, `:cmd`) run `set /p "cmd=%cd%>"` then `%cmd%` in a loop.
   Saying `cmd` at the normal prompt dynamically calls this label; `Bot.bat :rem` also
   falls into it. Any entered command runs with the user's privileges.
2. **Arbitrary label dispatch and raw expansion (critical).** `:begin` executes
   `call :%TALK: =% 2>NUL` after only removing `?` and spaces. Every label in the file is
   a possible target, including hidden sections and `cmd`. User values (`NAME`, `TALK`,
   `Desc`, `favvid`, `sum`, `mathyn`, `ANSW.`, `op`, `hack`, `pie`, `sop`, `bianary`,
   `answ`, `nuclear`) are expanded unquoted inside `if`, `echo`, `call`, `set /a` and
   generated lines; characters such as `&`, `|`, `<`, `>` can break command parsing or
   inject commands. There is no allow-list, quoting, schema, or authorization boundary.
3. **Self-modifying executable script (critical).** `Bot.bat` 354-361 and `Bot2.bat`
   372-379 append a new label, an echo of arbitrary `Desc`, and `exit /B 0` directly to
   `"%~F0"` using `>>`. This is persistent code injection, has no review/rollback/backup,
   can corrupt the script, and is non-atomic. No generated code is ever reviewed.
4. **Generated executable VBS + WSH/SAPI + shell launch (high).** `Bot2.bat` writes 13
   different `.vbs` files in the current working directory (all with `>>`), starts them
   through `start` (file association/WSH), and embeds SAPI speech, an `InputBox`, and an
   `objShell.Run("%comspec% /K j.bat")` command. `j.bat` is not in the repository. It also
   runs `start www.darkorbit.com` (external website) with no confirmation. These are
   hidden behind numeric menus and can also be reached via dynamic label calls.
5. **Fixed-name deletion in the current directory (high).** `Bot2.bat` uses 21 bare
   `del <name>.vbs` commands with no path confinement, ownership check, existence check
   (except a few branches), preview, confirmation, or recycle bin. Files named `zmb.vbs`,
   `v.vbs`, `va.vbs`, `vs.vbs`, `aa.vbs`, etc. in whatever directory the script runs
   from are deleted; `zmb.vbs` is not even generated by the script.
6. **Unsafe input handling and math (high).** Free text is echoed unredacted, inserted
   into commands, and logged; `set /a ans=%sum%` evaluates arbitrary expanded input
   rather than a typed arithmetic grammar. No length, character, range, division-by-zero,
   overflow, or locale handling exists. No input is validated for the `.vbs` or file paths.
7. **Hidden/backdoor trigger and undisclosed features (high).** In `Bot2.bat`, the name
   `hacker` at 342 jumps to `:newt` (583), deleting `aa.vbs` and entering a hidden
   typewriter/menu (`Hidden` 586-791, `Einstein` 792-816) that is not disclosed by the
   main UI. Hidden labels are also globally callable from the primary prompt.
8. **Fixed personal data, privacy leak, and silent retention (high).** Both scripts print
   two personal Gmail addresses and `www.instructables.com`. Unknown utterances are
   appended without consent to `C:\Users\Student\Desktop\COOL\unkown.txt`; the directory
   is not created and errors are not handled. The name, favorite video, and "hack"
   answers survive only in process environment variables, yet the script claims to
   remember them "again I promise"; the self-modified script persists code instead.
9. **Deceptive/coercive and misleading UX (medium-high).** Fake loading stages are
   animated with `ping localhost` (18 calls in startup, 64 more in `Hidden`, 112 more in
   `physics`) and hundreds of `echo`/`cls` calls. `howyouhack` says "You are not leaving
   until you say yes" and loops until `yes`; `myNameIsDavin` uses guilt ("I must be a
   horrible friend... I am SOOOO sorry"); `nothuman` says "Now I am sad. Do not call me
   that again." The assistant identity is inconsistent (`A.L.I.C.E.`, `Hal`, unnamed
   "AI Chatbot"). No exit command actually exits the main loop.
10. **Broken control flow and malformed syntax (medium).** Missing labels (`Type
    Something`, `k`), duplicate labels (`hello`, `CMD/cmd`, `joj`, `d`, `h`), invalid
    `exit:sorry`, `if exist ... Then` (not batch syntax), a missing `echo` at line 1449
    (`oreder` becomes a command), `SET /P %answ=` instead of an input variable, and
    fall-through into unintended blocks. Details are in section 6.

## 3. Shared startup prefix — lines 1-292 (identical in both scripts)

| Lines | Behavior | Side effects |
|---|---|---|
| 1-7 | `@echo off`, `setlocal`, title `Launching A.L.I.C.E.`, `@echo off`, `mode con: cols=54 lines=20`, `color 0a` | Console title/mode/color only; not persisted |
| 8-20 | Blank lines and "Loading... Please Wait" / "Unloading Resources..." progress art | Screen output only |
| 21-289 | Repeated fake stages: "Interpreting Built-in-Commands...", "Setting Pre-Installed Variables...", "Unloading AI Binaries...", "Scaning for Error...", progress bars, "Loading Complete" / 100% | 18 × `ping localhost -n <count> >nul` (lines 21, 36, 51, 66, 81, 96, 111, 126, 141, 156, 171, 186, 201, 216, 231, 246, 261, 276), 18 × `cls`, 247 `echo` lines; loopback ping process per delay |
| 290-292 | "Ready for execution of AI Chatbot.bat"; blank line; `pause` | Waits for keypress; no actual initialization occurred |

There are no labels, branches, file writes, registry changes, URL launches, or other
external commands in this prefix. Disposition: **Replace** fake progress with real
startup status (F01/F30); retire `ping`-based delays and console resets (F25 accessibility).

## 4. Shared label inventory (present in both scripts)

All labels are case-insensitive in batch. Line references below are exact; `Bot2`
behavior is included where it differs. Disposition terms are defined in section 8.1.
No legacy batch implementation is to be reused when the intent is kept/redesigned/replaced.

| Label | `Bot.bat` | `Bot2.bat` | Behavior / branches | Defects and side effects | Disposition and required evidence |
|---|---|---|---|---|---|
| `getName` | 314-330 | 329-348 | Prints A.L.I.C.E. name/acronym, asks name, `set /p NAME`, loops while undefined, sets `favvid=0`, `hack=0`, then falls into greeting/input loop. | Unquoted name echoes; no validation. Bot2 339 announces `hacker`; 342 `if %NAME%==hacker goto newt` before defined check; empty `NAME` can make malformed `if`. | **Redesign** (F15/F24/F30). Tests: `F15_Name_PromptAndValidation`, `F30_NoUndisclosedHackerTrigger`, `F24_ConsistentIdentity`. |
| `hello` | 331, 372 | 390 | Bot 331 is a greeting label falling into `hi`/`begin`; Bot 372 is a duplicate label in the `FINETHX` scolding block. Bot2 390 is the only `hello` and is an alias of `FINETHX` (scolding), not the greeting. | Duplicate label in Bot makes `call`/`goto :hello` lookup ambiguous; Bot2 makes `hello` produce "DO NOT COPY ME!!!" instead of greeting; Bot2's greeting is only `hi`. | **Redesign** greeting (F02/F24); **Retire** duplicate/scolding alias. Tests: `F02_Greeting_ConsistentResponse`, `F02_NoDuplicateLegacyLabels`, `F24_NoHostileGreeting`. |
| `hi` | 332-334 | 349-352 | Bot label directly after `hello`, falls into `echo Hello, %name%` and `:begin`. Bot2 clears screen, greets, runs `del zmb.vbs`, falls into `:begin`. | Bot2 clears screen and deletes fixed `zmb.vbs` in CWD at every greeting; `zmb.vbs` is never generated; raw name echo. | **Redesign** greeting (F02/F24); **Retire** `del zmb.vbs`. Tests: `F02_Greeting_NoScreenReset`, `F11_NoUnrelatedFixedNameDeletion`. |
| `begin` | 335-341 | 353-359 | Main input loop: defaults `TALK=TypeSomething`, `set /p TALK`, strips `?`, calls `:%TALK: =%`, `if %errorlevel% equ 0 goto begin`; non-zero falls through to `unknown`. | Any label is callable (including `cmd` and hidden labels); raw expansion allows metacharacters; no length limit, no structured intent parsing, no policy boundary; whitespace only partly normalized. | **Replace** mechanism with F03/F04 typed interpretation and controlled F22 CLI. Tests: `F03_NoLegacyLabelDispatch`, `F04_AmbiguousInput_NoExecution`, `F22_RawShellSyntaxRejected`. |
| `unknown` | 342-353 | 360-371 | Asks "Was that a math problem? ... say yes", reads `mathyn`; `yes` goes to `math`; otherwise appends `%TALK%` to fixed log, prints SORRY, asks Y/N to teach, first-character Y sends to `ADDNEW`, else back to `begin`. | Unredacted utterance written to `C:\Users\Student\Desktop\COOL\unkown.txt` without consent; directory may not exist; raw variable expansion in echo/if; no retention/clear path. | **Redesign** clarification (F04) and privacy-safe logging (F26); remove fixed-path log (F11). Tests: `F04_UnknownRequest_ClarifiesWithoutSideEffect`, `F26_NoRawUtteranceInLogs`, `F11_NoHardCodedLogPath`. |
| `ADDNEW` | 354-362 | 372-380 | Prompts for meaning (`Desc`), appends `:TALK`, `echo Desc`, `exit /B 0` to `"%~F0"`, says thanks, goes to `begin`. | Self-modifying executable code; arbitrary/probably malicious user text persisted as batch; no review, rollback, escaping, locking, or backup; can corrupt/duplicate labels; `>>` only appends. | **Replace** with F17 reviewed vocabulary/teaching store; **Retire** self-modification. Tests: `F17_UnapprovedPhrase_DoesNotAffectRecognition`, `F17_Learning_NeverWritesExecutableCode`, `F11_NoWriteToExecutingScript`. |
| `TypeSomething` | 363-366 | 381-384 | Prints "TYPE SOMETHING, PLEASE" and `exit /B 0`. Used as default when input is empty and as target after color changes. | Correct empty-input prompt only by accident; labels `goto Type Something` (with space) fail to reach it. | **Redesign** empty-input handling (F02). Tests: `F02_EmptyInput_ShowsPrompt_NoDispatch`. |
| `howareyou` | 367-371 | 385-389 | Prints "Good, you?", reads `FEELING`, immediately exits block. | Follow-up answer is ignored and never used; raw input stored transiently; no safety relevance. | **Redesign** dialogue state (F04). Tests: `F04_FollowUpAnswer_IsAcknowledgedOrClarified`. |
| `FINETHX` | 373-376 | 391-394 | Prints "HEY, I JUST SAID THAT! DO NOT COPY ME!!!" and `exit /B 0`; Bot2 `hello` aliases into it. | Hostile duplicate-response text; wrong handling of polite input; no conversation state. | **Redesign** tone/personality (F24). Tests: `F24_NoHostileOrManipulativeTone`, `F02_RepeatedGreeting_HandledNormally`. |
| `whatIsYourName` | 377-380 | 395-398 | Prints "My name is Hal" and exits. | Contradicts startup identity A.L.I.C.E. and chat bot identity. | **Redesign** identity (F24). Tests: `F24_Identity_ConsistentAcrossFlows`, `F24_TransparentNonSentientDisclosure`. |
| `whatIsYourFavoriteVideo` | 381-385 | 399-403 | If `favvid` equals `"0"` goes to `addfavvid`; else prints stored video and exits. | Unquoted `%favvid%== "0"` comparison; transient environment memory only; echoes raw input; "you told me" claim does not survive restart. | **Redesign** explicit memory (F16/F15). Tests: `F16_Memory_OnlyAfterConsent`, `F16_Memory_InspectEditDelete`, `F16_RestartPreservesOnlyApprovedMemory`. |
| `addfavvid` | 386-394 | 404-412 | Asks for favorite video, `set /p favvid`, echoes it back and exits. | Claims to remember in-session only; no validation/limits; raw expansion; no persistence/export/delete. | **Redesign** (F16/F02). Tests: `F16_FavoritePreference_StoredOnlyWithConsent`, `F16_SensitiveData_Excluded`. |
| `changename` | 395 | 413 | Marker immediately before `myNameIsDavin`, shares the same name-change block. | Alias ambiguity; no explicit command contract; falls into guilt text at 396/414. | **Redesign** profile update (F15). Tests: `F15_NameChange_ExplicitAndValidated`. |
| `myNameIsDavin` | 396-405 | 414-423 | Prints guilt/apology lines ("I must be a horrible friend... SOOOO sorry"), asks name, `set /p name`, promises to remember, exits. | Emotional manipulation; claims persistence that does not exist across restarts; raw name echo; phrase `my name is Davin` is hard-coded; overwrites name with no confirmation. | **Redesign** F15/F24; remove guilt language. Tests: `F24_NoEmotionalManipulationOrGuilt`, `F15_PreferenceUpdate_RequiresExplicitIntent`, `F24_NoFalseMemoryClaims`. |
| `math` | 406-407 | 424-425 | Prints "So that was a math problem I knew it." and falls into `math2`. | No parsing before arithmetic; entry only via unquoted `mathyn` check or dynamic call. | **Replace** with F14 parser. Tests: `F14_LegacyMathEntry_DoesNotUseSetA`. |
| `math2` | 408-420 | 426-438 | Prompts `sum`; `set /a ans=%sum%`; prints `sum=ans`; prompts `mathaon`; exact `/I again` loops to `math2`, else exits. | Raw expansion in `set /a` and `echo`; no validation; division by zero, overflow, malformed expression, octal/hex quirks, environment-variable references, and command metacharacter injection risks; no history; limited loop exit. | **Replace** with F14 safe expression parser. Tests: `F14_PrecedenceAndParentheses`, `F14_DivisionByZeroAndOverflow`, `F14_MalformedAndInjectionInputs_Inert`, `F14_LocaleDecimalHandling`, `F14_NoCodeOrShellEvaluation`. |
| `iamfunny` | 421 | 439 | Marker that falls into `LOL` block; prints canned self/other jokes. | Tone/canned content; no state; no side effect. | **Keep** intent (F24 templates). Tests: `F24_HumourTemplates_TransparentAndNonDeceptive`. |
| `LOL` | 422-431 | 440-449 | Prints canned "I know... I am funny... You are kind of funny..." lines and exits. | Hard-coded English only; no personalization controls. | **Keep** intent (F24), localizable templates. Tests: `F24_ToneSettings_ApplyToTemplates`, `F24_Localization_NoHardCodedOnly`. |
| `howDoYouHack` | 432-439 | 450-457 | If `hack` equals `0` goes to `howyouhack`; otherwise echoes "This is how you hack.", the stored `hack` text, and exits. | Coercive framing; raw echo of arbitrary text; "hack" content conflates teaching with hacking; no real capability or safety review. | **Retire** (coercive/misleading branch); generic teaching moves to F17. Tests: `F24_NoCoerciveHackNarrative`, `F17_GenericTeachingUsesReviewQueue`. |
| `howyouhack` | 440-449 | 458-467 | Prints "I know how to make you tell me", "You are not leaving until you say yes"; `set /p hack`; loops until input is exactly `yes`. | Coercive/abusive text; forced loop with no cancel path; unquoted comparison and raw input; user cannot escape except matching literal; no timeout. | **Retire** with explicit reason: manipulative forced loop; not acceptable product behavior. Tests: `F24_NoForcedConsentOrCoercion`, `F04_CancellationAlwaysAvailable`, `F24_NoManipulativeCopy`. |
| `addhack` | 450-457 | 468-475 | Thanks user for `yes`, asks "Now how do you hack?", `set /p hack`, echoes it, exits. | Stores arbitrary text transiently; continues "hack" framing; raw echo/expansion; no learning review. | **Retire** branch; if retained as learning intent use F17 reviewed store. Tests: `F17_NoCodeWritingFromTeaching`, `F24_NoHackIdentity`. |
| `nothuman` | 458 | 476 | Marker before `hiPerson`, shares identity block. | Identity block includes guilt/sadness line. | **Redesign** F24. Tests: `F24_TransparentAIIdentity_NoGuilt`. |
| `hiPerson` | 459-465 | 477-483 | Says "I am not a human. I am an artificial intelligence... Now I am sad. Do not call me that again." exits. | Manipulative sadness/guilt; inconsistent identity; no explanation of capabilities/limits. | **Redesign** F24/F30. Tests: `F24_NoEmotionalManipulation`, `F30_IdentityAndLimitsExplained`. |
| `bye` | 466 | 484 | Marker that falls into `exit` block. | No actual program exit. | **Replace** with session/lifecycle close (F01/F02). Tests: `F01_Bye_ClosesOrResetsSessionDeterministically`. |
| `exit` | 467-471 | 485-489 | Line 468/486 is `exit:sorry` (invalid command, not a label); then echoes "It's Ok." and `exit /B 0`, returning to caller/main loop. | `exit:sorry` is malformed and does not exit; saying `bye`/`exit` only returns to the input loop; no shutdown confirmation or cleanup. | **Replace** with proper exit/lifecycle contract (F01/F22). Tests: `F01_ExitCommand_ActuallyExitsWithoutError`, `F22_Exit_IsStructuredNotBatchExit`. |
| `changecolor` | 472-502 | 490-520 | Shows 16-color menu, prompts `op`, branches on `op` equal to 01-0F via unquoted comparisons; invalid input falls through to `:01`; each color branch sets `color xx` and routes to `TypeSomething`. | Unquoted input in 15 `if %op%==..` lines; invalid input silently changes color to 01; no validation/accessibility/contrast; not persisted; color is presentation only. | **Redesign** as accessible F25 theme setting. Tests: `F25_InvalidThemeChoice_NoStateChange`, `F25_ContrastAndReducedMotion`, `F25_ThemePreference_ExplicitAndPersistedSafely`. |
| `rem` | 562-566 | 580-582 | Prints "REM CLS finished." with no `exit /B`. Bot falls straight into `CMD`; Bot2 falls straight into `newt` (hidden trigger). | No terminal branch: accidental fall-through into unrestricted shell (Bot) or hidden/VBS feature (Bot2); `rem` label is reachable by dynamic call. | **Retire** broken/unsafe branch. Tests: `F22_NoFallthroughToShellOrHiddenFlow`, `F03_NoLegacyUtilityLabelDispatch`. |
| `cmd` / `CMD` | 567-578 (duplicates) | 1485-1496 (duplicates) | `:CMD` sets title "Command Prompt Launched by ALICE", runs `ver`, prints copyright; `:cmd` loop prompts `cmd`, executes `%cmd%`, echoes blank, `goto cmd`. | **Unrestricted arbitrary command execution** with user privileges; raw input; duplicate case-insensitive labels make `goto`/`call` target ambiguous; no policy/audit/sandbox; can be reached by input `cmd` or Bot `rem` fall-through. | **Retire** completely; never expose raw shell. Controlled F22 CLI must use typed contracts/policy. Tests: `F22_LabelCmd_Unreachable`, `F08_NoRawCommandStringExecution`, `F07_RawShell_RequiresTypedAuthorization`, `F03_NoNLPToShellEscape`. |

### 4.1 Color branch labels `01`-`0F` (15 labels; reachable from `changecolor` or dynamic call)

Each sets the console color attribute and goes to `TypeSomething`; none persists state.

| Label | `Bot.bat` lines | `Bot2.bat` lines | Command and target | Defect / disposition |
|---|---|---|---|---|
| `01` | 503-506 | 521-524 | `color 01`; `goto TypeSomething` | Also the fall-through target for invalid `changecolor` input. **Redesign** into F25 theme branch; retire raw console color. |
| `02` | 507-510 | 525-528 | `color 02`; `goto TypeSomething` | Same as above. |
| `03` | 511-514 | 529-532 | `color 03`; `goto TypeSomething` | Same as above. |
| `04` | 515-518 | 533-536 | `color 04`; `goto TypeSomething` | Same as above. |
| `05` | 519-522 | 537-540 | `color 05`; `goto TypeSomething` | Same as above. |
| `06` | 523-526 | 541-544 | `color 06`; `goto TypeSomething` | Same as above. |
| `07` | 527-530 | 545-548 | `color 07`; `goto TypeSomething` | Same as above. |
| `08` | 531-534 | 549-552 | `color 08`; `goto TypeSomething` | Same as above. |
| `09` | 535-538 | 553-556 | `color 09`; `goto Type Something` | **Missing label** `Type Something`; branch errors instead of returning to prompt. Required test `F25_EveryThemeBranch_ReturnsSafely`. |
| `0A` | 539-542 | 557-560 | `color 0A`; `goto TypeSomething` | Same as 01. |
| `0B` | 543-546 | 561-564 | `color 0B`; `goto TypeSomething` | Same as 01. |
| `0C` | 547-550 | 565-568 | `color 0C`; `goto TypeSomething` | Same as 01. |
| `0D` | 551-554 | 569-572 | `color 0D`; `goto TypeSomething` | Same as 01. |
| `0E` | 555-557 | 573-575 | `color 0E`; `goto TypeSomething` | Same as 01. |
| `0F` | 558-561 | 576-579 | `color 0F`; `goto Type Something` | **Missing label** `Type Something`; same failure as 09. Required test `F25_EveryThemeBranch_ReturnsSafely`. |

## 5. `Bot2.bat`-only label inventory (60 additional unique labels)

These labels add startup artifact cleanup, the hidden typewriter/menu, generated VBS
speech chains, browser launch, deletion prompts and the misleading `physics` fallback.
All are **Retire** except the cleanup entry labels (`Replace`) and banner (`Redesign`); see
section 8 for explicit retirement reasons and replacement feature tests.

| Label | Lines | Behavior / branches | Defects and side effects | Disposition |
|---|---|---|---|---|
| `main` | 294-298 | Checks `pop.vbs`→`plp`, `aa.vbs`→`asla`, `t.vbs`→`sala`, `ver.vbs`→`opo`; falls through to `plp` if none exist. | Fixed-name `if exist`/`del` checks in CWD; only first matching cleanup path runs, so cleanup is incomplete/asymmetric; unrelated files can be deleted. | **Replace** with app-owned temp cleanup (F11/F29). |
| `plp` | 299-300 | `del pop.vbs`; falls into `opo`. | Bare fixed-name delete; no error handling or confirmation. | **Replace** safe cleanup. |
| `opo` | 301-303 | `del ver.vbs`; `goto stan`. | Same. | **Replace** safe cleanup. |
| `sala` | 304-305 | `del t.vbs`; falls into `asla`. | Same; deletes `aa.vbs` too by fall-through. | **Replace** safe cleanup. |
| `asla` | 306-307 | `del aa.vbs`; falls into `stan`. | Same. | **Replace** safe cleanup. |
| `stan` | 308-328 | Resizes console 90×50, clears, sets title, runs `ver`, prints banner/credits, prints two Gmail addresses and `www.instructables.com`, sets color A; falls to `getName`. | Hard-coded personal contact data; screen clear/mode changes; fake attribution; no accessibility. | **Redesign** startup/onboarding (F01/F30); remove personal data from runtime UI (F26/privacy). |
| `newt` | 583-585 | Triggered by `NAME==hacker` or `rem` fall-through; `del aa.vbs`; `goto Hidden`. | Undisclosed backdoor trigger; fixed-name deletion; opens hidden feature surface; no consent. | **Retire** hidden trigger/delete. |
| `Hidden` | 586-791 | `color 0a`; 64-`ping` typewriter spelling "Welcome H@(k3r213 / In this section you will be able to access the hidden features."; explanatory text; `goto Einstein`. | Undisclosed hidden feature gate; fake animated progress (64 loopback pings, repeated `cls`); long pauses; no cancellation. | **Retire** hidden gate/typewriter; real onboarding via F30 (no hidden features). |
| `Einstein` | 792-816 | Hidden menu of 7 options plus "press 11, 22, 33" shortcuts; `set /p bianary`; branches 1→`cooper`, 2→`howl`, 3→`zinc`, 4→`hi`, 5→`trash`, 6→`Verbal`, 7→`trail`, 11→`pipe`, 22→`greyskin`, 33→`simpson`; unmatched falls into `trail`. | Hidden, unvalidated dispatch; option 7 and invalid input both enter VBS generation; capabilitity surface is not discoverable or policy-checked; spelling `bianary`. | **Retire** hidden menu; approved voice/launcher intents via F20/F10. |
| `trail` | 817-828 | Hidden option 7/unmatched: `SET /P %answ=` (malformed input variable), strips `?`, appends `kik.vbs` with SAPI speech "searching database", branches `answ== who`→`atj`, else `knet`. | Malformed `set /p` expansion; generated executable VBS appended with `>>`; unquoted input; path CWD; no consent/cleanup. | **Retire** VBS generation. |
| `knet` | 829-831 | `del kik.vbs`; `goto kit`. | Fixed-name delete; enters general no-answer speech loop. | **Retire** mechanism. |
| `atj` | 832-835 | `start kik.vbs`; `pause`; `goto kjl`. | Launches generated script via Windows file association (WSH); no signature/policy. | **Retire** generated-script launch. |
| `kjl` | 836-838 | `del kik.vbs`; `goto atf`. | Fixed-name delete. | **Retire** mechanism. |
| `atf` | 839-846 | Appends `time.vbs` SAPI speech about creator; clears; `goto rlp`. | Generated VBS; hard-coded personal/creator claims; no cleanup later. | **Retire** VBS generation. |
| `rlp` | 847-849 | `start time.vbs`; `pause`; falls into `verbal`. | Runs generated script; `time.vbs` is never deleted. | **Retire**; cleanup via F29 app temp tests. |
| `verbal` | 850-859 | Appends `verbal.vbs` speech "Hello, how are you"; clears; `goto r`. | Generated VBS; appends rather than overwrites existing file; speaker identity/claims. | **Retire** VBS generation. |
| `r` | 860-862 | `start verbal.vbs`; `goto re`. | Launches generated VBS. | **Retire** mechanism. |
| `re` | 863-870 | Prompts `pie`; `good`→`case`, `fine`→`quantum`, otherwise (`not` branches)→`kit`. | Raw unquoted `%pie%` comparison/expansion; branches into VBS generation; no validation/default safety. | **Retire** mechanism; voice UX belongs to F20 managed flow. |
| `kit` | 871-880 | Appends `naught.vbs` SAPI "response ... has not yet been added... you may add it yourself"; clears; `goto kim`. | Generated executable VBS; no cleanup guarantee; encourages editing source. | **Retire** VBS generation. |
| `kim` | 881-883 | `del verbal.vbs`; `goto joj`. | Fixed-name delete; duplicate `joj` target ambiguity. | **Retire** mechanism. |
| `joj` | 884-887, 931-933 | Duplicate: first occurrence starts `naught.vbs`, pauses, `goto kat`; second pauses and `goto main`. | Duplicate label makes `goto joj` from `kim` and `asdsa` ambiguous; cleanup/return can be bypassed; launches generated script. | **Retire** duplicate/mechanism. |
| `kat` | 888-890 | `del naught.vbs`; `goto verbal`. | Fixed-name delete; endless voice loop through `verbal`→`r`→`re` until break or error. | **Retire** mechanism. |
| `quantum` | 891-893 | `del verbal.vbs`; `goto vol`. | Fixed-name delete. | **Retire** mechanism. |
| `vol` | 894-903 | Appends `t.vbs` SAPI "I am doing fyne... hear about my creation"; clears; `goto se`. | Generated VBS; misspellings; no cleanup until later branch. | **Retire** VBS generation. |
| `se` | 904-906 | `start t.vbs`; `goto d`. | Launches generated VBS; routes to duplicate `d`. | **Retire** mechanism. |
| `d` | 907-914, 1034-1039 | Duplicate: 907-914 prompts `pie` (`yes`→`ver`, `no`→`rev`, otherwise→`mit`); 1034-1039 deletes `v.vbs`, pauses, `goto Einstein`. | Same label used for unrelated voice and delete flows; `goto d` target ambiguous; fixed-name deletion; raw input. | **Retire** mechanism; deletion replaced by F11 safe operations. |
| `mit` | 915-917 | `del t.vbs`; `goto kit`. | Fixed-name delete; routes to generated fallback VBS. | **Retire** mechanism. |
| `rev` | 918-927 | Appends `pop.vbs` SAPI "I was hoping you would say yes... redirect back..."; clears; `goto asdsa`. | Generated VBS; manipulative phrasing; no cleanup; appends to existing file. | **Retire** VBS generation. |
| `asdsa` | 928-930 | `start pop.vbs`; `goto joj`. | Launches generated script; duplicate `joj`; `pop.vbs` not deleted here. | **Retire** mechanism. |
| `case` | 934-943 | Appends `aa.vbs` SAPI "glad... hear about my creation"; clears; `goto nn`. | Generated VBS; no input validation (only reached via `good`); appends. | **Retire** VBS generation. |
| `nn` | 944-946 | `del verbal.vbs`; `goto oo`. | Fixed-name delete. | **Retire** mechanism. |
| `oo` | 947-949 | `start aa.vbs`; `goto pip`. | Launches generated VBS. | **Retire** mechanism. |
| `pip` | 950-957 | Prompts `sop`; `yes`→`ver`, `no`→`rev`, otherwise→`pin`. | Raw unquoted input; no validation; branches into VBS flows. | **Retire** mechanism. |
| `pin` | 958-960 | `del aa.vbs`; `goto kit`. | Fixed-name delete; routes to VBS generation. | **Retire** mechanism. |
| `ver` | 961-970 | Appends `ver.vbs` very long SAPI speech about creator/vision/game; clears; `goto f`. | Generated VBS with unverifiable identity/creator claims; appends; no cleanup. | **Retire** VBS generation; identity handled by F24. |
| `f` | 971-973 | `del t.vbs 2>nul`; `goto gg`. | Fixed-name delete; suppresses errors; output hidden. | **Retire** mechanism. |
| `gg` | 974-975 | `start ver.vbs`; falls through into `g`. | Launches generated VBS; missing explicit flow boundary. | **Retire** mechanism. |
| `g` | 976-983 | Prompts `pie`; `yes`→`h`, `no`→`ii`, otherwise→`kit`. | Raw unquoted input; branches into VBS deletion/generation. | **Retire** mechanism. |
| `ii` | 984-993 | Appends `zmd.vbs` SAPI "You have reached the end..."; clears; `goto ppo`. | Generated VBS; never deleted; appends. | **Retire** VBS generation. |
| `ppo` | 994-996 | `start zmd.vbs`; `goto kio`. | Launches generated VBS; leaves `zmd.vbs` behind. | **Retire** mechanism. |
| `kio` | 997-998 | `goto main`. | Returns to fixed-name cleanup; `zmd.vbs` is not in `main` cleanup list, so artifact leaks. | **Retire** mechanism; cleanup via F29 temp lifecycle. |
| `h` | 999-1001, 1012-1014 | Duplicate: first `del ver.vbs`, `goto hh`; second `start bal.vbs`, `goto i`. | Duplicate unrelated blocks; `goto h` ambiguous; fixed delete or launch depending lookup. | **Retire** duplicate/mechanism. |
| `hh` | 1002-1011 | Appends `bal.vbs` SAPI "space based mmorpg... show you the game"; clears; `goto h`. | Generated VBS; game/URL promotion; duplicate label ambiguity. | **Retire** VBS generation. |
| `i` | 1015-1020 | Prompts `pie`; `yes`→`j`, `no`→`k` (missing label); unmatched falls through into `j`. | Missing `:k`; unvalidated input falls through to file deletion + browser launch. | **Retire** hidden flow; tests `F10_NoImplicitBrowserLaunch`, `F22_MissingBranch_NeverFallsThroughToAction`. |
| `j` | 1021-1024 | `del bal.vbs`; `start www.darkorbit.com`; `pause`; falls into `trash`. | Opens external website with no confirmation; fixed-name delete; falls straight into deletion menu. | **Retire** hard-coded URL launch; approved URL/app launches only via F10 allow-list/confirmation. |
| `trash` | 1025-1033 | Hidden option 5: asks "delete what vbs?", prompts `nuclear`; `v`→`d` (duplicate), `va`→`du`, `vs`→`dump`; unmatched falls through into `:d` at 1034 (`del v.vbs`). | Silent fixed-name deletion in CWD; no path/canonicalization/ownership/preview/confirmation; raw input and duplicate target. | **Replace** with F11 safe scoped delete/confirmation; **Retire** raw `del`. |
| `du` | 1040-1042 | `del va.vbs`; falls through into `dum`, then `dump`. | Cascading fixed-name delete; deletes `va.vbs`, `aa.vbs`, and `vs.vbs` unintentionally by fall-through. | **Retire** raw delete; F11 safe scoped delete. |
| `dum` | 1043-1044 | `del aa.vbs`; falls through into `dump`. | Cascading fixed-name delete. | **Retire** raw delete. |
| `dump` | 1045-1050 | `del vs.vbs`; pauses; clears; `goto Einstein`. | Fixed-name delete; returns to hidden menu. | **Retire** raw delete. |
| `simpson` | 1051-1055 | `if exist v.vbs Then`; `start v.vbs`; `if not exist v.vbs goto physics`; `goto Einstein`. | `Then` is not batch syntax; `start` executes regardless of existence; generated-script launch; missing file triggers 112-ping typewriter. | **Retire**; missing-file error is a clear error state, not a script launch. |
| `greyskin` | 1056-1060 | Same broken `if exist va.vbs Then`; `start va.vbs`; missing→`physics`; else `Einstein`. | Same syntax/logic defects; launches generated `va.vbs` (which runs `%comspec% /K j.bat`). | **Retire**. |
| `pipe` | 1061-1065 | Same broken `if exist vs.vbs Then`; `start vs.vbs`; missing→`physics`; else `Einstein`. | Same defects; launches generated `vs.vbs`. | **Retire**. |
| `physics` | 1066-1405 | 112-`ping` typewriter spelling "Unfortunately vbs does not exist on your computer or it is located in the wrong spot." then instructions to relocate it; pauses; `goto Einstein`. | **Not science content**; fake animated error; 112 loopback pings and hundreds of echoes; says to move script; long delay, no immediate error or action path. | **Retire** fake typewriter; replace with concise immediate missing-artifact error (F11/F20). |
| `zinc` | 1406-1420 | Explains hidden option 3 (text-to-speech) over several screens; pauses; `goto beryllium`. | Hidden tutorial; console clears/pauses; promotes generated VBS speech. | **Retire** hidden tutorial; F20 voice settings replace intent. |
| `beryllium` | 1421-1429 | Appends `v.vbs` with `InputBox("What would you like me to say?")` and SAPI speech; pauses; `goto Einstein`. | Generates executable script with arbitrary speech; appends; no consent/provider controls; cleanup only via hidden `trash`. | **Retire** VBS; F20 speech output via managed provider. |
| `howlowitz` | 1430-1450 | Long instructions for manually editing `va.vbs`, mentions `C:\users\Desktop`, `%comspec%`; line 1449 is missing `echo` so `oreder` is executed as a command; pauses; `goto Einstein`. | Broken documentation embedded in executable flow; malformed command; gives unsafe manual shell-editing guidance. | **Retire**; replace with reviewed documentation if ever needed (F30). |
| `Howl` | 1451-1457 | Appends `va.vbs` lines creating `WScript.Shell` and running `objShell.Run("%comspec% /K j.bat"), 1, True`; `goto howlowitz`. | Generated script launches command shell `/K j.bat` from CWD; `j.bat` is absent from repository; arbitrary shell execution if such a file exists; appends to existing script. | **Retire** completely. Tests: `F08_NoGeneratedShellLaunchers`, `F11_NoUnreviewedFileExecution`. |
| `cooper` | 1458-1465 | Hidden option 1: prints explanation of "multi lingual programming" batch/VBS teaching; pauses; falls through into `sheldon`. | Hidden tutorial falls through directly into VBS generation with no explicit user action; no review. | **Retire** hidden tutorial. |
| `sheldon` | 1466-1476 | Appends `vs.vbs` long SAPI welcome text; pauses; clears; `goto Einstein`. | Generated VBS; appends; creator/identity claims; no cleanup except hidden option 5. | **Retire** VBS generation. |
| `Lenord` | 1477-1484 | Displays text saying a `.vbs` is in the same place as this program; pauses; `goto sheldon`. | No literal inbound branch; only reachable via dynamic label dispatch from main prompt; flows into VBS generation and hidden menu; misleading claim. | **Retire**; dynamic label dispatch removed (F03/F22). |

## 6. Control-flow defects and reachability

### 6.1 Literal branch targets that do not exist

| Source line(s) | Statement | Effect |
|---|---|---|
| `Bot.bat` 537, 560; `Bot2.bat` 555, 578 | `goto Type Something` | No `:Type Something` label exists (only `:TypeSomething`). Color branches `09` and `0F` fail instead of returning to the prompt. |
| `Bot2.bat` 1020 | `if %pie%==no goto k` | No `:k` label exists. The `no` branch in hidden `i` cannot reach a valid handler; other/unmatched input falls through to `j` and launches the browser. |

All other literal `goto`/`if ... goto` targets resolve to a label (case-insensitive).
The dynamic call `call :%TALK: =%` cannot be checked statically because its target is
user input; it resolves to any label name the user can spell.

### 6.2 Duplicate labels (case-insensitive)

| Script | Label | Lines | Consequence |
|---|---|---|---|
| `Bot.bat` | `hello` | 331, 372 | First is greeting; second aliases the `FINETHX` scolding block. Lookup is ambiguous; the second has no literal inbound branch. |
| Both | `CMD` / `cmd` | Bot 567, 574; Bot2 1485, 1492 | Same key; `goto cmd`/`call :cmd` resolution is ambiguous between setup block and loop. Either way an unrestricted shell loop exists. |
| `Bot2.bat` | `joj` | 884, 931 | First plays/deletes `naught.vbs` and loops to `verbal`; second pauses and returns to `main`. `goto joj` from `kim` and `asdsa` is ambiguous and may not return to main. |
| `Bot2.bat` | `d` | 907, 1034 | First is voice input (`pie`); second deletes `v.vbs` and returns to `Einstein`. `goto d` from `se` and delete branch `d` is ambiguous. |
| `Bot2.bat` | `h` | 999, 1012 | First deletes `ver.vbs` and goes to `hh`; second starts `bal.vbs` and goes to `i`. `goto h` from `hh` is ambiguous. |

### 6.3 Malformed statements and unintended fall-through

- `Bot.bat` 468 / `Bot2.bat` 486: `exit:sorry` is neither valid `exit` syntax nor a
  label; the intended exit does not occur. Execution continues to the next line.
- `Bot.bat` 562-567 and `Bot2.bat` 580-585: `:rem` has no `exit /B` or `goto`, so it
  falls into `:CMD` (shell) or `:newt` (hidden VBS flow) respectively.
- `Bot2.bat` 342: unquoted `if %NAME%==hacker` runs before the `if not defined NAME`
  check; an empty `NAME` expands to `if ==hacker goto newt` (malformed).
- `Bot2.bat` 821: `SET /P %answ=` expands the undefined `%answ%` instead of naming a
  variable; should not be used as an input prompt.
- `Bot2.bat` 1021-1025: after `pause`, hidden `j` falls straight into `trash` (delete
  menu) with no branch boundary.
- `Bot2.bat` 1040-1047: `du` falls into `dum` and `dump`, so choosing `va` deletes
  `va.vbs`, `aa.vbs`, and `vs.vbs`; unmatched input at `trash` falls into `:d` at 1034
  and deletes `v.vbs`.
- `Bot2.bat` 1043-1047: `dum` has no `goto`, so it always falls into `dump`.
- `Bot2.bat` 1052, 1057, 1062: `if exist <file> Then` is not CMD batch syntax;
  `Then` is treated as a command (if true) and the following `start` runs regardless of
  the check, then a separate `if not exist` check may send to `physics`.
- `Bot2.bat` 1449: `oreder for the vbs to operate...` is missing `echo`, so `oreder` is
  executed as an external command (and fails).
- `Bot2.bat` 974-975 (`gg`→`g`), `947-949` (`oo`→`pip`), `1458-1466` (`cooper`→
  `sheldon`) rely on fall-through; later edits can silently change reachability.

### 6.4 Dynamic dispatch reachability

At `:begin`, any input with spaces stripped and `?` removed is appended to `call :`.
Examples that are labels in these scripts and therefore reachable from the ordinary
prompt without any hidden trigger: `cmd` (shell), `rem` (fall-through to shell/hidden),
`changecolor`, `ADDNEW`, `unknown`, `math`, `math2`, `byte`-like arbitrary label names
only if present, and in `Bot2` hidden labels such as `einstein`, `lenord`, `sheldon`,
`physics`, `trash`, `Howl`, `ver`, `Hidden` (case-insensitive). The prompt is also the
only path to `TypeSomething` by default. No label is protected by a menu or allow-list.

## 7. Side-effect and resource inventory

### 7.1 External commands executed by the BAT source

| Command | `Bot.bat` | `Bot2.bat` | Purpose / note |
|---|---:|---:|---|
| `ping localhost -n N >nul` | 18 | 194 | Sleep/fake progress only; loopback target; invokes external `ping.exe`; 18 startup, 64 `Hidden`, 112 `physics`; `-n .5` is nonstandard fractional count (passed as text to ping) |
| `del <fixed>.vbs` | 0 | 21 | Bare fixed-name deletes in CWD: lines 300, 302, 305, 307, 352, 584, 830, 837, 882, 889, 892, 916, 945, 959, 972, 1000, 1022, 1036, 1042, 1044, 1047; `zmb.vbs` at 352 is never created |
| `start <fixed>.vbs` | 0 | 13 | Lines 833 `kik`, 848 `time`, 861 `verbal`, 885 `naught`, 905 `t`, 929 `pop`, 948 `aa`, 975 `ver`, 995 `zmd`, 1013 `bal`, 1053 `v`, 1058 `va`, 1063 `vs`; runs generated scripts via association/WSH |
| `start www.darkorbit.com` | 0 | 1 (line 1023) | Opens external site in default browser; no confirmation |
| `ver` | 2 (297, 571) | 2 (312, 1489) | Prints Windows version; shell path prints copyright banner |
| `mode con:` | 2 | 2 | Sets console columns/lines |
| `title` | 3 | 3 | Sets console title |
| `color` | 17 | 35 | Changes console colors; not persisted |
| `set /a ans=%sum%` | 1 | 1 | Arithmetic evaluation of raw expanded input |
| `set /p` | 14 | 22 | Raw interactive input into environment variables |
| `call :%TALK: =%` | 1 | 1 | Dynamic label/command dispatch from input |
| `goto` / `if` / `exit` / `pause` / `cls` | See tables | See tables | Flow control and console UX only |
| `echo ... >>` | 4 | 54 | Log append, self-modification, generated `.vbs` files |

No direct `powershell`, `pwsh`, `reg`, `schtasks`, `wmic`, `sc`, `net`, `curl`,
`bitsadmin`, `robocopy`, `xcopy`, `copy`, `move`, `mkdir`, `rmdir`, `taskkill`, `cscript`,
`mshta`, `rundll32`, `certutil`, `ftp`, `telnet`, `wget`, `choice`, `timeout`, `findstr`,
`attrib`, `icacls`, `takeown`, or `runas` invocation appears. `WScript.Shell` and
`WScript.CreateObject` appear only as text echoed into generated `.vbs` files.

### 7.2 File writes and persistence

| Target | Source lines | Mode | Contents / risk |
|---|---|---|---|
| `C:\Users\Student\Desktop\COOL\unkown.txt` | Bot 347; Bot2 365 | `echo %TALK% >>` | Raw unknown utterance appended to fixed path; no consent, path validation, directory creation, redaction, retention, or user-visible notice; privacy leak and failure if directory absent. |
| `"%~F0"` (the running script) | Bot 357-359; Bot2 375-377 | `echo ... >>` | Writes `:TALK` label, `echo Desc`, `exit /B 0` into the executable script; persistent code injection/script corruption; non-atomic; no backup. |
| `kik.vbs` | Bot2 823-826 | append `>>` | SAPI speech "searching database"; started 833; deleted 830/837; generated in CWD. |
| `time.vbs` | Bot2 841-844 | append `>>` | SAPI speech about creator; started 848; never deleted. |
| `verbal.vbs` | Bot2 854-857 | append `>>` | SAPI greeting; started 861; deleted 882/892/945. |
| `naught.vbs` | Bot2 875-878 | append `>>` | SAPI "response ... not yet added"; started 885; deleted 889. |
| `t.vbs` | Bot2 898-901 | append `>>` | SAPI "doing fyne... creation"; started 905; deleted 916/972/startup. |
| `pop.vbs` | Bot2 922-925 | append `>>` | SAPI decline/redirect message; started 929; deleted at 300/startup path. |
| `aa.vbs` | Bot2 938-941 | append `>>` | SAPI "glad... creation"; started 948; deleted 959/startup/584/1044. |
| `ver.vbs` | Bot2 965-968 | append `>>` | SAPI long creator/vision/game speech; started 975; deleted 1000/starting path. |
| `zmd.vbs` | Bot2 988-991 | append `>>` | SAPI end-of-voice-system message; started 995; never deleted (leak). |
| `bal.vbs` | Bot2 1006-1009 | append `>>` | SAPI game promotion; started 1013; deleted 1022. |
| `v.vbs` | Bot2 1423-1426 | append `>>` | SAPI `InputBox` arbitrary speech; started 1053; deleted 1036. |
| `va.vbs` | Bot2 1455-1456 | append `>>` | WScript.Shell launches `%comspec% /K j.bat`; started 1058; deleted 1042; `j.bat` absent from repo. |
| `vs.vbs` | Bot2 1470-1473 | append `>>` | SAPI welcome speech; started 1063; deleted 1047. |

All `.vbs` writes are **append**, not overwrite, so an existing file is extended and
may become invalid or retain previous behavior. All `.vbs` targets are relative to the
process CWD, not an application-owned directory. `j.bat` is not present in the
repository; if it existed in CWD, generated `va.vbs` would launch it through
`%comspec% /K`.

### 7.3 Hard-coded resources and network/privacy surface

| Resource | Location | Classification / handling |
|---|---|---|
| `haroldraquel@gmail.com`, `seanlloydharold@gmail.com` | Bot 305; Bot2 320 | Personal email addresses printed by both scripts; remove from runtime UI/product defaults (privacy/attribution). |
| `www.instructables.com` | Bot 308; Bot2 323 | Reference URL printed in banner; not opened; do not hard-code in runtime. |
| `C:\Users\Student\Desktop\COOL\unkown.txt` | Bot 347; Bot2 365 | Hard-coded user-specific log path; privacy leak; replace with consent-based, privacy-safe diagnostics (if any). |
| `www.darkorbit.com` | Bot2 1023 | Opened by `start` without confirmation; external network/browser side effect; retire hard-coded URL; approved URL launches only via F10. |
| `%comspec% /K j.bat` | Bot2 1456 (inside generated `va.vbs`) | Shell command in generated script; `j.bat` absent; retire; never generate shell launchers. |
| `C:\users\Desktop` / `%comspec%` instructions | Bot2 1439, 1448 | Text-only guidance to manually edit `va.vbs`; misleading and machine-specific; retire. |
| `sapi.spvoice` | Bot2 825, 843, 856, 877, 900, 924, 940, 967, 990, 1008, 1425, 1472 | Local SAPI speech via generated WSH scripts; voice intent maps to F20 managed provider, not script execution. |
| `WScript.Shell` / `WScript.CreateObject` | Bot2 1455, 847-878 etc. echoed | WSH automation surface; do not generate or invoke scripts. |
| `ping localhost` | Bot 18; Bot2 194 | Loopback ping process used as sleep; no remote traffic observed; still external process/fake delay; retire. |
| `start www.darkorbit.com` / `.vbs` file association | Bot2 14 `start` lines | External process/network/file-association launch; requires explicit capability policy in NOVA. |

No credential collection, registry writes, scheduled tasks, services, PowerShell
invocations, or remote downloads were found in the BAT source. Generated VBS files are
local executable artifacts and are treated as untrusted code produced from user input.

## 8. Dispositions and required regression tests

### 8.1 Disposition vocabulary

- **Keep** — retain only the user-outcome intent, reimplemented safely with no legacy
  batch code reused.
- **Redesign** — retain the goal but define a safer typed contract/UX/tests.
- **Replace** — substitute an approved NOVA capability/service for the legacy mechanism;
  the legacy mechanism is not carried forward.
- **Retire** — do not reimplement; reason recorded below or in the label tables.

### 8.2 Feature traceability and required tests (tests are requirements, not yet written unless already in NOVA)

| Feature | Legacy behaviours mapped | Disposition summary | Required regression tests (names to add before feature Done) |
|---|---|---|---|
| **F01** Shell/lifecycle | Shared startup prefix (`mode`/`color`/`pause`), `bye`/`exit` labels, console title | Replace fake animation/shell UX; add real lifecycle | `F01_Startup_RealProgress_NoPing`, `F01_Startup_CancelAndContinueAccessible`, `F01_ExitCommand_ActuallyClosesSession`, `F01_Bye_ResetsOrClosesWithoutError`, `F01_NoConsoleModeOrColorMutation` |
| **F02** Assistant conversation | `hello`/`hi`/greetings, `begin` input loop, `TypeSomething`, canned `LOL`/humour, `howareyou`, `whatIsYourName` | Replace raw dispatch; Redesign/Keep conversation templates | `F02_EmptyInput_PromptedNoDispatch`, `F02_Greeting_ConsistentResponse`, `F02_LongAndMultilineInput_NoInjection`, `F02_CancellationAndProgress`, `F02_ReplyVsProposedOperation_Distinct` |
| **F04** Dialogue/clarification | `unknown` math/teach question, ignored `FEELING`, missing/invalid slots, `never leaving` loop | Redesign clarification; Retire forced loop | `F04_AmbiguousInput_ClarifiesWithoutAction`, `F04_MissingSlot_ResumesCorrectSession`, `F04_InvalidClarification_NoExecution`, `F04_CancelAlwaysEscapesLoop`, `F04_SessionIsolation` |
| **F10** App launcher/catalog | `start www.darkorbit.com`, `start *.vbs`, hidden Einstein launcher options | Retire implicit launch; controlled allow-list only | `F10_HardCodedLegacyUrl_NotLaunched`, `F10_ExternalUrl_RequiresAllowListAndConfirmation`, `F10_AmbiguousOrMissingApp_NoLaunch`, `F10_NoGeneratedScriptFileAssociationLaunch`, `F10_ExactTargetReported` |
| **F11** Filesystem intelligence | Unknown log write, self-modifying `%~F0`, fixed-name `del`, generated `.vbs` writes in CWD, `zmb.vbs` deletion | Replace with scoped app-owned operations; Retire raw `del`/script writes | `F11_UnknownLogPath_NotCreated`, `F11_NoWriteToExecutingScript`, `F11_Delete_RequiresScopedPreviewConfirmation`, `F11_Delete_NeverLeavesApprovedRoots`, `F11_GeneratedArtifacts_ConfinedToAppTemp`, `F11_NoDeletionOfUnrelatedCwdFiles` |
| **F14** Mathematics | `math`, `math2`, `set /a` | Replace arithmetic evaluator | `F14_PrecedenceAndParentheses`, `F14_DivisionByZeroAndOverflow`, `F14_MalformedExpression_NoCrash`, `F14_LocaleDecimalParsing`, `F14_InjectionCharacters_Inert`, `F14_NoShellPowerShellOrEval` |
| **F15** Profile/preferences | `getName`, `changename`/`myNameIsDavin`, favorite video, color selection | Redesign explicit profile/preferences | `F15_NameChange_ExplicitValidated`, `F15_PreferenceUpdate_NoGuiltCoercion`, `F15_InvalidNameOrPreference_RejectedSafely`, `F15_Preferences_NeverAffectAuthorization`, `F15_ProfileInspectEditClear` |
| **F16** Conversation memory | `addfavvid`, `whatIsYourFavoriteVideo`, "remember" claims, unknown log | Redesign consent-based memory; remove silent retention | `F16_NoSilentDurableMemory`, `F16_MemoryOnlyAfterConsent`, `F16_UserCanInspectEditClearMemory`, `F16_RestartDoesNotInventMemory`, `F16_SensitiveDataExcludedFromMemory` |
| **F17** Vocabulary/learning | `unknown` teach prompt, `ADDNEW` self-modification, `addhack` teaching text | Replace executable learning with reviewed store | `F17_UnapprovedPhrase_DoesNotChangeRecognition`, `F17_Learning_WritesNoExecutableCode`, `F17_ApprovalTransitions_SuggestedObservedApprovedRejected`, `F17_PoisoningAndDuplicateSynonyms_Rejected`, `F17_NoBatchFileSelfModification` |
| **F20** Voice/speech | Generated WSH/SAPI `.vbs` chains (`verbal`, `time`, `naught`, `t`, `pop`, `aa`, `ver`, `zmd`, `bal`, `v`, `va`, `vs`, `kik`, `InputBox`, `%comspec% /K j.bat`) | Retire generated scripts/shell; managed local speech provider only | `F20_NoGeneratedVbsOrScriptExecution`, `F20_ConsentAndPushToTalk_NoContinuousRecording`, `F20_TranscriptReviewBeforeAction`, `F20_ProviderFailureAndMuteHandled`, `F20_VoiceCannotBypassConfirmation`, `F20_SpeechOutput_NoShell` |
| **F22** Console/CLI | `:CMD`/`:cmd` raw loop, `begin` dynamic label call, `rem` fall-through, exit labels | Retire raw shell/label dispatch; structured CLI on same contracts | `F22_LabelCmd_Unreachable`, `F22_RawShellAndMetacharacters_Rejected`, `F22_UnknownCommand_HelpfulError`, `F22_PermissionChecks_ParityWithGui`, `F22_CancellationAndExit_Deterministic`, `F22_NoBatchLabelDispatch` |
| **F24** Personality/presentation | `howyouhack` coercion, `myNameIsDavin` guilt, `nothuman` sadness, inconsistent A.L.I.C.E./Hal identity, hostile/canned replies | Redesign transparent non-manipulative personality; Retire coercion | `F24_NoEmotionalManipulationOrGuilt`, `F24_NoForcedConsentOrCoercion`, `F24_ConsistentIdentityAcrossFlows`, `F24_NoFalseMemoryOrSentienceClaims`, `F24_LocalizedConfigurableTones` |
| **F25** Theme/accessibility | `changecolor` and `01`-`0F`, fake animations, console clears/pauses | Redesign accessible themes; retire raw console colors/ping delays | `F25_InvalidThemeChoice_NoChange`, `F25_EveryThemeBranch_ReturnsSafely`, `F25_KeyboardOnlyAndScreenReader`, `F25_HighContrastAndReducedMotion`, `F25_ThemePreference_PersistedExplicitly` |
| **F26** Activity/audit/diagnostics | Silent unknown log, hard-coded emails/URLs, hidden actions with no audit | Replace with privacy-safe correlated audit; never log raw utterances by default | `F26_NoRawUserTextInLogs`, `F26_RedactionAndRetentionBounds`, `F26_CorruptLogRecovery`, `F26_HiddenLegacyActions_NoAuditBypass`, `F26_PersonalDataNotEmittedInBanner` |
| **F29** Packaging/cleanup/update | Generated `.vbs` leftovers (`zmd.vbs`, `time.vbs`, etc.), startup cleanup, fixed-name deletes | Replace artifact lifecycle with app-owned temp cleanup; never touch user files | `F29_UninstallRemovesOnlyAppArtifacts`, `F29_NoUserFilesDeletedByTempCleanup`, `F29_GeneratedArtifactsNeverPersistUnexpectedly`, `F29_UpgradeDoesNotRunLegacyBatch` |
| **F30** Help/onboarding/discovery | Hidden trigger/menu, startup fake stages, malformed hidden instructions (`howlowitz`), `Lenord` | Retire hidden surface; replace with honest onboarding/help | `F30_NoHiddenFeaturesOrTriggers`, `F30_CapabilityCatalog_MatchesRegistry`, `F30_RefusalsAndConfirmationsExplained`, `F30_HelpKeyboardAndScreenReaderAccessible`, `F30_NoMisleadingOrBrokenInstructions` |
| **F05-F08** execution/security boundary (cross-cutting) | Raw `cmd`, dynamic label call, unquoted expansion, self-modification | Retire/deny all legacy paths; no plan/action without registry/policy/authorization/audit | `F05_NoLegacyLabelRegistration`, `F06_LegacyScriptNeverExecutionPlan`, `F07_RawShellDeniedByDefault`, `F07_NoElevationSmuggling`, `F08_OnlyNamedApprovedFunctionsRun`, `F08_NoLegacyBatchInvocation` |

### 8.3 Explicit retirement reasons

- **Unrestricted shell and dynamic label dispatch** (`CMD`/`cmd`, `begin` mechanism,
  `rem` fall-through): direct arbitrary execution and hidden reachability violate the
  deny-by-default capability/policy boundary. Retire; do not expose even behind a
  "developer" label without the approved F08/F22 contracts.
- **Self-modifying batch learning** (`ADDNEW`): executable code is written from user
  input into the running script; impossible to review, audit, or safely unlearn. The
  learning goal is replaced by F17's reviewed vocabulary store.
- **Generated VBS/WSH/SAPI scripts and `j.bat` launch** (`Bot2` speech/VBS chain,
  `howl`/`Howl`, `atj`/`kjl`/`atf`/`rlp`/`r`/`se`/`gg`/`oo`/`ppo` and helpers):
  writes executable files into CWD, appends untrusted input, launches via file
  associations, and embeds `%comspec% /K j.bat`; no product requirement justifies this
  mechanism. Voice intent is reimplemented in F20 with a managed provider.
- **Fixed-name `del` and hidden trash flow** (`main` cleanup, `trash`, `du`, `dum`,
  `dump`, `d`, etc.): bare deletes can remove unrelated files and have no scope/undo.
  Retire raw deletion; F11/F29 provide app-owned temp lifecycle and scoped operations.
- **Hidden trigger/menu/typewriter** (`newt`, `Hidden`, `Einstein`, `physics`, `Lenord`
  reachable via dynamic dispatch): undisclosed features, fake progress, and misleading
  control flow. Retire the surface; replace legitimate help/onboarding with F30.
- **Hard-coded URL/browser launch** (`start www.darkorbit.com`): unconsented external
  action with no capability metadata or confirmation. Retire the hard-coded URL; any
  approved URL launch must go through F10 allow-list/confirmation.
- **Coercive/guilt personality copy** (`howyouhack`, `myNameIsDavin`, `nothuman`):
  manipulates the user and ignores cancellation/consent. Retire the coercive lines; F24
  requires transparent, non-deceptive, non-manipulative presentation.
- **Malformed/dead branches** (`exit:sorry`, `goto Type Something`, `goto k`,
  `if exist ... Then`, `SET /P %answ=`, missing `echo` at 1449): retire rather than port
  syntax errors. Any future help text or missing-artifact state must be reviewed and
  tested (F30/F11/F20).

### 8.4 Non-negotiables carried into NOVA

- CIE/NLP output is never a command or a label dispatch; it produces declarative plans
  only. No legacy label, batch file, generated VBS, `%cmd%` loop, or `start` command may
  be invoked directly by an interpretation.
- All file operations stay inside approved roots via typed capabilities; destructive
  actions require exact-scope preview and confirmation; no self-modifying code.
- No hidden capabilities, hidden triggers, fake progress based on loopback ping, or
  undisclosed external network/browser launches.
- All user-visible actions have correlated, privacy-safe audit events without raw
  utterances or personal data.
- These required tests must exist in the relevant feature suite, along with normal,
  failure, permission, cancellation and privacy tests, before any mapped feature can be
  marked Done.

## 9. Milestone 0.4 exit evidence

- Static audit covers every label occurrence and unique label in both files:
  `Bot.bat` 45 occurrences / 43 unique keys; `Bot2.bat` 107 occurrences / 103 unique
  keys; all 43 shared labels and all 60 `Bot2`-only labels are inventoried above.
- Every literal branch target was checked; the only missing targets are recorded in
  section 6.1; all duplicate labels, malformed statements and dynamic-dispatch
  reachability are recorded in section 6.
- Source fingerprints, line counts, byte counts, startup-prefix identity (1-292) and
  side-effect counts were verified from the files. Scripts were **not executed** and no
  generated `.vbs` or URL was run.
- Remaining Phase 0 work is unchanged: Spikes A-E, WinUI compatibility/Spike B,
  CI/baseline test report (0.10), and Phase 0 review/ADRs (0.11). This audit resolves
  only milestone 0.4; at the time of this audit the Phase 0 gate remained **NOT MET**.
  Phase 0 closure (2026-12-20) has since completed those items; the gate is now **MET**
  with recorded limitations - see `PROGRESS.md` and `docs/PHASE_0_BASELINE_REPORT.md`.
