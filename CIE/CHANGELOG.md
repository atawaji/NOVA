# CIE 1.0 — rework status

Tracks `NOVA_CIE_Complete_Rework_Plan.txt`. Each phase lists what is done and what
remains.

## Phase 0 — preserve and audit
- [x] Original `IntentEngine.*` projects inventoried, then removed once the new
      `CIE.*` solution reached feature parity (build + 136 tests green).
- [x] Baseline behaviour captured as regression tests (`IntegrationTests`,
      `UnderstandingTests`).
- [x] Review defects fixed and locked in (`DialogueRegressionTests`, 17 tests):
      `Complete()` no longer hardcodes high confidence; `minimumScore` is enforced;
      negation is evaluated before disambiguation and pending-choice resolution;
      a chosen candidate follows normal slot validation and score checks; follow-ups
      report the resolved intent and its score; later slot prompts use the intent's
      own prompt; the dialogue verdict beats the ambiguity flag.

## Phase 1 — foundation
- [x] Solution and project boundaries (`CIE.Core`, `CIE.Cli`, `CIE.Tests`).
- [x] Public contracts separated from implementations (`CIE.Contracts`).
- [x] Structured configuration (`EngineOptions`, `ScoringProfile`).
- [x] Typed results and error handling (`InterpretationResult`, `ConfigurationLoadResult`).
- [x] Diagnostics (`EngineDiagnosticsSnapshot`, `DiagnosticEvent`).
- [x] Cancellation support on `Interpret`.
- [x] No mutable internal collections leak (snapshots returned).
- [ ] .NET 10 LTS — blocked in this sandbox: musl libc aarch64 image, Microsoft's
      .NET builds are glibc-only, apk has only dotnet8/dotnet9, and downloaded
      installers cannot be executed. Target is centralized in
      `Directory.Build.props` + `global.json`, so migration is a one-line change on
      a machine with the .NET 10 SDK.
- [ ] Microsoft.Extensions.Logging / DI container integration (diagnostics events are
      the current seam).

## Phase 2 — text engine
- [x] Unicode/diacritic/case/whitespace/punctuation/contraction normalization.
- [x] Original input preserved with a normalized→original offset map.
- [x] Typed tokens with original offsets (word, number, decimal, date, time,
      filename, punctuation, symbol, contraction).
- [x] Stemmer behind `IStemmer`, conservative about identifiers and digits.
- [x] Stop words, phrase segmentation, n-grams, language identifier interface.

## Phase 3 — vocabulary
- [x] One-way and bidirectional mappings, multi-word phrases.
- [x] Domains/namespaces, enable/disable, duplicate detection, conflict reporting.
- [x] Import/export with schema version.
- [ ] Context-sensitive synonyms (mapping active only inside a domain context).

## Phase 4 — intent definitions
- [x] Full definition model (id, name, description, domain, priority, enabled,
      patterns, examples, slots, keywords, exclusions, steps, metadata).
- [x] Fluent `IntentBuilder` + `PatternBuilder`.
- [x] Typed required/optional slots with prompts and allowed values.
- [x] Declarative JSON definitions with validation and duplicate detection.

## Phase 5 — entities
- [x] Built-in types: number, decimal, percentage, date, time, duration, email, url,
      filename, folder.
- [x] Typed validation contract (`EntityValidation`), resolved values.
- [x] Overlap resolution by priority/length/position.
- [x] Slot validation rejects placeholders and wrong types.
- [ ] Application/person/location recognizers (need host-provided dictionaries).

## Phase 6 — recognition
- [x] Pattern, keyword, example-similarity and context strategies producing evidence.
- [x] Configurable weights, negative evidence, specificity, slot completeness.
- [x] Ranking, normalization, ambiguity detection with structured choice request.
- [x] Confidence evaluation with reasons.
- [ ] Labelled evaluation corpus with per-intent precision/recall.

## Phase 7 — language understanding
- [x] Negation detection and scope.
- [x] Question detection (punctuation, question words, inverted auxiliaries).
- [x] Command detection, tense indicators, conditional detection.
- [x] Exclusion conditions on intents.
- [ ] Entity-to-action relationships.

## Phase 8 — dialogue
- [x] Independent sessions (release blocker) + concurrency test.
- [x] Typed slot filling, multi-slot queues, re-ask on invalid answers.
- [x] Disambiguation state with retained candidates.
- [x] Cancellation, reset, intent replacement, conversation history.
- [ ] Explicit session timeout enforcement (option exists, not enforced).

## Phase 9 — learning
- [x] Correction capture, approval states, duplicate detection.
- [x] Versioned persistence, rollback (`Forget`), export/import.
- [x] Approved-only influence on recognition.
- [x] Persistence split behind `ILearningRepository` (`CIE.Contracts`) with a JSON
      implementation in `CIE.Storage`; atomic write via temp file + move.
- [ ] Review UI/API surface for bulk approval.

## Phase 10 — planning
- [x] Declarative plans with typed parameters, dependencies, permissions,
      preconditions, expected outcomes, risk, confidence, missing information.
- [x] Plan status (`Ready`/`Incomplete`/`Rejected`) and JSON serialization.
- [ ] Plan validation against a host capability registry (host responsibility).

## Phase 11 — integration and CLI
- [x] CLI demonstrating the complete pipeline (`:why`, `:plan`, `:teach`, `:approve`).
- [x] Configuration loading (`--config`).
- [x] Diagnostics.
- [x] README with API and integration examples.

## Phase 12 — quality
- [x] 191 tests across 14 projects: unit, integration, regression, dialogue,
      concurrency, configuration, learning, storage, fuzz.
- [x] `./tools/release-check.sh` — one-command release gate (build + all tests +
      CLI smoke test).
- [x] Benchmarks project (`benchmarks/CIE.Benchmarks`, BenchmarkDotNet) builds;
      running a full suite is left to a release machine.
- [x] Release hygiene: `.gitignore` excludes build output, IDE state and scratch
      files; `./tools/package.sh` builds a verified source-only ZIP.
- [ ] API compatibility checks.

## Known gaps
1. .NET 10 upgrade — environment-blocked here (musl libc; no dotnet10 SDK available).
2. Session timeout is configurable but not enforced.
3. A labelled evaluation corpus is not in place.
4. Application/person/location entity types need host-supplied dictionaries.
