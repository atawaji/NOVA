# Project notes

## Stack
- .NET 8 (C# 12), solution `CIE.sln`, 11 libraries + CLI + 13 test projects:
  `src/CIE.Contracts` (root: public API + shared data contracts), then
  `CIE.Text`, `CIE.Vocabulary`, `CIE.Entities`, `CIE.Intents`, `CIE.Understanding`,
  `CIE.Classification`, `CIE.Dialogue`, `CIE.Planning`, `CIE.Learning`,
  `CIE.Storage`, and `src/CIE.Core` (engine/config/demo, assembly `CIE.Core`).
- `src/CIE.Cli` is the console app (assembly `cie`). `samples/CIE.Sample.Host` is a
  minimal host; `benchmarks/CIE.Benchmarks` uses BenchmarkDotNet.
- Versions are centralized: `Directory.Packages.props` (PackageVersion) +
  `Directory.Build.props` (TargetFramework). Never put a Version on a
  PackageReference — that is NU1008.
- The rework plan asks for .NET 10 LTS (C# 14), but it is **not installable in this
  sandbox**: the image is musl libc (aarch64), Microsoft's .NET builds are glibc-only,
  apk ships only `dotnet8-sdk`/`dotnet9-sdk` (no dotnet10), and the sandbox blocks
  running downloaded installers. `Directory.Build.props` holds the single
  `TargetFramework`/`LangVersion` switch — migrating is a one-line change there plus
  `global.json`, on a machine that actually has the .NET 10 SDK.

## Dependency direction (do not create a cycle)
- `CIE.Contracts` references nothing. It holds the DTOs that appear in the public
  API (`IIntentEngine`, `InterpretationResult`, `IntentDefinition`, `SlotType`,
  `SessionState`, `ActionPlan`, `LanguageSignals`, `ScoringProfile`,
  `LearningModel`, `VocabularyModel`).
- Behaviour stays in the module assemblies. If a module needs a type from another
  module, that type probably belongs in `CIE.Contracts` instead.
- `SlotType` lives in Contracts on purpose: `SlotValue` (results) and
  `SlotValidator` (entities) both need it, so keeping it in Intents would cycle.

## Build / run / test in this sandbox
- The .NET SDK is installed via `apk add dotnet8-sdk` (not preinstalled).
- Always export: `DOTNET_CLI_HOME=/tmp/dnhome DOTNET_EnableWriteXorExecute=0`
  (without `DOTNET_CLI_HOME` the CLI crashes with "File size limit exceeded").
- **Release check (use this):** `./tools/release-check.sh` builds the solution, runs
  every test project and smoke-tests the CLI. It must print `RELEASE CHECK PASSED`.
- **`dotnet test` does NOT work here**: vstest's test-host probe fails with
  "Could not find 'dotnet' host for the 'ARM64' architecture" (DOTNET_ROOT /
  symlink workarounds did not help). `tools/CIE.TestRunner` is a reflection runner
  that loads each test assembly and invokes its facts/theories directly; the release
  check already calls it. Use it by hand as:
  `dotnet run --project tools/CIE.TestRunner -- $(ls tests/*/bin/Debug/net8.0/CIE.*.Tests.dll)`
- CLI smoke run: `./src/CIE.Cli/bin/Debug/net8.0/cie < input.txt`
  (`--store <path>` for learning persistence, `--config <path>` for JSON intents,
  `--strict` for the strict scoring profile).
- **Source release package:** `./tools/package.sh [out.zip]` (needs `apk add zip`).
  Writes `dist/cie-release.zip` with `bin/`, `obj/`, `.polydev/`, `tmp/`, `.git/`
  and local learning state excluded, then asserts none of them leaked. `.polydev/`
  is PolyDev IDE state (command history + ~166 per-edit `.bak` files) and is in
  `.gitignore` — it must never ship.

## Architecture invariants (do not regress)
- **No conversation state on the engine.** Every pending question, collected slot,
  ambiguity candidate and history list lives in `SessionState`, owned by one
  `IConversationSession`. A session records which engine instance created it and is
  rejected by another instance. This is the plan's release blocker.
- **Slots belong to the intent that asked for them.** If the top intent differs from
  the current one, the session's slots are cleared before merging new ones —
  otherwise a stale slot makes an unrelated sentence look complete.
- **Context is never sufficient evidence.** The `context` weight is only added when
  the intent already matched a pattern, so a weak match cannot be promoted by
  conversation history alone.
- **Negation words are stop words for matching but signals for understanding.** They
  are filler in `PatternMatcher` (so a pattern can see past "not") and are read by
  `LanguageAnalyzer` to reject the utterance.
- **A plan requires an actionable command.** Questions, past-tense statements and
  negations are `Recognized`/`Rejected` and never produce a plan.
- **A completed follow-up carries its own verdict.** A slot answer like "notepad"
  matches no intent, so `DetermineOutcome` checks the dialogue turn's action and the
  session's slots before falling back to the (empty) candidate list.
- **The dialogue verdict beats the ambiguity flag.** `DetermineOutcome` checks
  `turn.Action` (Rejected / AskForSlot / Disambiguate) BEFORE `ambiguity.IsAmbiguous`.
  Otherwise a negated command that ties two intents reports `NeedsDisambiguation`
  even though the dialogue manager already rejected it. With the shipped profiles the
  negation penalty (0.60) keeps a negated match below `MinimumScore`, so the ordering
  defect is latent — it becomes live as soon as a profile lowers `MinimumScore`.
- **`InterpretationResult.Score` is the RESOLVED intent's score.** For a completed
  follow-up the answer text scores nothing, so the result, the history entry and the
  plan's `Confidence` all use the turn's earned score — never the answer utterance's
  top-ranked candidate score.
- **Typed slots reject placeholders.** `SlotValidator` refuses generic words
  ("application", "file", "it") and values equal to the slot name.
- **A slot question needs real evidence.** `DialogueManager` only opens a slot
  question when the top candidate matched a pattern or has example similarity above
  `ScoringProfile.ExampleSupportThreshold`. Without it, "the weather is pleasant
  today" asked "which application should I open?" off a 0.02 keyword-only score.
  A partial pattern ("set volume to") still asks — it matched, only the value is
  missing. Pending answers and disambiguation are resolved before this gate.

## Design decisions worth remembering
- **Persistence is split from learning state.** `ILearningRepository` +
  `LearningSnapshot` live in `CIE.Contracts`; the JSON implementation
  (`JsonLearningRepository`) lives in `CIE.Storage`. `LearningStore` implements
  `ILearningSnapshotSource` and delegates all serialization, so a SQLite adapter can
  be added without touching the learning module. Dependency direction is
  `Learning -> Storage -> Contracts` (Storage must never reference Learning).
- `JsonLearningRepository.Save` writes to `<path>.tmp` and moves it into place, so a
  crash mid-write cannot corrupt an existing learning file.
- Pattern matching is contiguous, but filler tokens (stop words) may be skipped
  *between* parts; a slot skips filler before capturing. Parts may not be reordered —
  this is what keeps matching predictable rather than bag-of-words.
- Synonym expansion is applied per alternative through `SynonymDictionary.Variants`.
  One-way mappings expand forward only; the reverse lookup is indexed for
  bidirectional mappings only.
- Vocabulary conflicts are reported (`VocabularyLoadReport.Conflicts`), not silently
  resolved: a word that is already an alternative elsewhere cannot become a new
  canonical form.
- Scoring weights live in `ScoringProfile` (Default/Strict/Lenient); evidence is
  recorded per signal so `InterpretationResult.Explanation` is always readable.
- Only `LearningState.Approved` phrases influence recognition. Corrections start as
  `Suggested`, promote to `Observed` after 3 observations, and require an explicit
  `Approve`.
- Declarative configuration is all-or-nothing: a document with errors registers
  nothing (`ConfigurationLoadResult.Success`).
- **Confidence is never invented by the dialogue layer.** `DialogueManager.Complete`
  reports the assessment earned by recognition (`ConfidenceAssessment`), and a
  follow-up reports the one saved in `SessionState.PendingConfidence` when the slot
  question was asked. Only `Medium` is ever recorded at ask time (the ask path is
  gated by pattern evidence), so a below-minimum match can ask but can never
  complete as `High`. `Advance`'s `minimumScore` parameter is the completion gate —
  it must never be removed or ignored again (there is a test asserting it is used).
- **Negation is checked BEFORE ambiguity and pending-choice resolution.**
  `DialogueManager.Advance` handles `language.IsNegated` before resolving retained
  candidates, and a resolved candidate re-enters the normal pattern-support, slot
  validation, and minimum-score path. A choice must never call `Complete()` directly.
- **A result reports the RESOLVED intent, not the top-ranked one.** A follow-up
  answer ("75") has no intent evidence of its own, so `IntentEngine.Interpret`
  prefers `turn.IntentId` over the top candidate for `IntentId`/`IntentName` and the
  history entry.
- **Every slot prompt uses the intent's own prompt.** Both the first and every
  subsequent prompt go through `PromptFor(intentId, slotName)` (declared prompt →
  registered prompt → generic fallback); never call the one-argument `PromptFor`.
