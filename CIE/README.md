# CIE — Custom Intent Engine

A deterministic, explainable natural-language understanding and dialogue engine for
.NET. No LLM, no embeddings, no network calls: the same input always produces the
same structured result.

CIE interprets language and returns a **declarative** result. It never executes
anything — no processes, no files, no system calls. The host application validates
the returned plan against its own capability registry.

## What it does

```
text  ->  normalize -> tokenize -> entities -> recognize -> score -> confidence
      ->  dialogue (slot filling / disambiguation) -> plan
```

| Stage | Output |
|---|---|
| Normalization | lowercase, diacritic-folded text **plus a map back to the original offsets** |
| Tokenization | typed tokens (word, number, decimal, date, time, filename, punctuation) with original offsets |
| Entity extraction | typed, validated entities with overlap resolution |
| Recognition | ranked candidates, each with weighted evidence |
| Confidence | `High` / `Medium` / `Low` / `None` with human-readable reasons |
| Dialogue | `Execute`, `AskForSlot`, `Disambiguate`, `Clarify`, `Rejected` |
| Planning | declarative plan with typed parameters, permissions and risk metadata |

## Quick start

```csharp
var engine = new IntentEngine();

engine.RegisterIntent(new IntentBuilder("application.open", "Open application")
    .WithPattern(PatternBuilder.Create()
        .Optional("please")
        .Alternative("open", "launch", "start")
        .Slot("application", SlotType.Application)
        .Build())
    .Requires("application", SlotType.Application, "Which application should I open?")
    .WithStep("application.launch", "application")
    .Build());

var session = engine.CreateSession();          // isolated conversation

var first = engine.Interpret("open an application", session);
// first.Outcome == NeedsClarification
// first.Turn.Prompt == "Which application should I open?"

var second = engine.Interpret("notepad", session);
// second.Outcome == ReadyForPlanning
// second.Plan.Steps[0].Parameters["application"] == "notepad"
```

## Public API

The whole engine is reachable through two contracts (`CIE.Contracts`):

```csharp
public interface IIntentEngine
{
    IConversationSession CreateSession();
    InterpretationResult Interpret(string input, IConversationSession session);
    InterpretationResult Interpret(string input, IConversationSession session, CancellationToken ct);
    void RegisterIntent(IntentDefinition definition);
    void RegisterEntityType(EntityTypeDefinition definition);
    void AddSynonyms(string canonical, VocabularyDomain domain, params string[] alternatives);
    EngineOptions Options { get; }
    IReadOnlyList<IntentDefinition> Intents { get; }
    ILearningStore Learning { get; }
    EngineDiagnosticsSnapshot Diagnostics { get; }
}
```

`InterpretationResult` distinguishes six outcomes so a host never needs to inspect
internals:

`Unknown` · `Recognized` · `NeedsClarification` · `NeedsDisambiguation` ·
`ReadyForPlanning` · `Rejected`

## Sessions are isolated

This was the release blocker in the rework plan and is now a hard invariant:

- All dialogue state (pending question, collected slots, ambiguity candidates,
  history, variables) lives in `SessionState`, owned by one `IConversationSession`.
- The engine holds **no** conversation state, only read-only intent definitions.
- A session created by one engine instance is rejected by another (`ArgumentException`).
- 40 concurrent sessions are covered by a test.

## Understanding: commands vs. related sentences

The same vocabulary produces deliberately different results:

| Input | Outcome |
|---|---|
| `open notepad` | `ReadyForPlanning` |
| `please open notepad` | `ReadyForPlanning` |
| `can you open notepad?` | `Recognized` (question, no plan) |
| `do not open notepad` | `Rejected` (negation) |
| `why is notepad open?` | `Recognized` → `application.status` |
| `i opened notepad yesterday` | `Unknown` / `Recognized` (past tense, no plan) |
| `open an application` | `NeedsClarification` (placeholder is not a value) |

## Typed slots

A slot answer is validated against its declared `SlotType`; invalid answers are
re-asked instead of being accepted as arbitrary text.

```csharp
.Requires("level", SlotType.Number, "What volume level (0-100)?")
```

`"loud"` → rejected, re-ask. `"075"` → accepted and normalized to `"75"`.

## Declarative configuration

Intents and vocabulary can be loaded from JSON without recompiling:

```csharp
var result = engine.LoadConfigurationFile("configuration/intents/applications.json");
if (!result.Success)
    foreach (var error in result.Errors) Console.WriteLine(error.Message);
```

Pattern syntax: words, `[optional]`, `(a|b)` alternatives, `{slot:SlotType}`.

```json
{ "id": "application.open", "patterns": ["[please] (open|launch) {application:Application}"] }
```

Loading is all-or-nothing: a document with errors registers nothing.

## Learning is controlled

A learned phrase is never an unquestionable command. States:
`Suggested` → `Observed` (after repeated corrections) → `Approved` (explicit) or
`Rejected`. Only `Approved` phrases may influence recognition. Persistence is
versioned JSON (`schemaVersion: 2`) and future versions are refused.

## Layout

```
src/CIE.Contracts/      public API, results, diagnostics, shared contracts
  Engine/               IIntentEngine, IConversationSession, EngineOptions
  Results/              InterpretationResult, outcomes, evidence
  Slots/                SlotType
  Intents/ Entities/ Dialogue/ Planning/ Learning/ Vocabulary/ Classification/
                        data contracts shared across modules
src/CIE.Text/           normalizer, tokenizer, stemmer, stop words, segmentation
src/CIE.Vocabulary/     synonym graph, domains
src/CIE.Entities/       entity extraction, slot validation
src/CIE.Intents/        intent definitions, pattern builder, pattern matcher
src/CIE.Understanding/  negation, questions, tense, conditionals
src/CIE.Classification/ scoring profile, scorer, confidence, ambiguity
src/CIE.Dialogue/       session state, dialogue manager
src/CIE.Planning/       declarative plans
src/CIE.Learning/       corrections, approval states, versioned storage
src/CIE.Storage/        storage abstractions + JSON repository
src/CIE.Core/           IntentEngine, sessions, configuration, demo domain
src/CIE.Cli/            interactive CLI
samples/CIE.Sample.Host       minimal host integration
benchmarks/CIE.Benchmarks     BenchmarkDotNet (normalizer, tokenizer)
tests/                  14 xUnit projects, one per module
tools/                  release-check.sh, package.sh + reflection test runner
configuration/          intents, vocabulary and entity reference files
```

## Build, run, test

```bash
export DOTNET_CLI_HOME=/tmp/dnhome DOTNET_EnableWriteXorExecute=0

./tools/release-check.sh                       # build + all tests + CLI smoke test
./tools/package.sh                             # source-only release ZIP -> dist/

dotnet build CIE.sln
dotnet run --project src/CIE.Cli               # interactive
dotnet run --project samples/CIE.Sample.Host   # minimal host
dotnet run -c Release --project benchmarks/CIE.Benchmarks
dotnet test tests/CIE.Text.Tests               # on a standard SDK
```

`./tools/release-check.sh` is the release gate: it builds the solution, runs every
test project and smoke-tests the CLI, printing `RELEASE CHECK PASSED` on success.

In this sandbox `dotnet test` cannot start its test host (see `AGENTS.md`), so the
release check runs the suite through `tools/CIE.TestRunner`, a reflection runner.

`./tools/package.sh` builds the source release ZIP (`dist/cie-release.zip`). It
excludes `bin/`, `obj/`, `.polydev/` (IDE state), `tmp/`, `.git/` and local learning
state, and fails if any of them leaks into the archive. The result builds and passes
the release check on its own.

## CLI

```
> open an application
  ask: Which application should I open?
> notepad
  outcome: ReadyForPlanning
  plan: plan(application.open) [Ready]: application.launch

:why <text>                  full score breakdown and evidence
:plan <text>                 JSON plan
:teach <text> => <intent>    record a correction (starts as Suggested)
:approve <text>              approve a learned phrase
:vocab                       vocabulary and learning summary
:new                         fresh session
```

## Design guarantees

- **Deterministic** — no randomness, no model, no network.
- **Explainable** — every score is a list of named evidence with weights.
- **Predictable matching** — patterns are ordered, not bag-of-words; filler may be
  skipped but parts may not be reordered.
- **No silent learning** — unreviewed mappings never change recognition.
- **No execution** — plans are data; the host decides whether to act.
