using CIE.Classification.Confidence;
using CIE.Classification.Scoring;
using CIE.Contracts;
using CIE.Entities.Validation;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using CIE.Understanding.Negation;

namespace CIE.Dialogue.Orchestration;

/// <summary>
/// Per-session dialogue orchestration: typed slot filling, disambiguation,
/// correction, cancellation and reset. Every decision is scoped to the session
/// passed in — no state is held on this class.
/// </summary>
public sealed class DialogueManager
{
    private readonly Dictionary<string, string> _prompts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IntentDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gives the manager the intent definitions so slot types are known.</summary>
    public void RegisterIntent(IntentDefinition definition) => _definitions[definition.Id] = definition;

    public DialogueManager AskFor(string slotName, string prompt)
    {
        _prompts[slotName] = prompt;
        return this;
    }

    public string PromptFor(string slotName) =>
        _prompts.TryGetValue(slotName, out var prompt) ? prompt : $"What is the {slotName}?";

    /// <summary>
    /// Prompt precedence: the intent's own declared prompt wins, then a
    /// prompt registered with the dialogue manager, then a generic question.
    /// </summary>
    public string PromptFor(string intentId, string slotName)
    {
        if (_definitions.TryGetValue(intentId, out var intent) &&
            intent.Slot(slotName)?.Prompt is { Length: > 0 } declared)
            return declared;

        return PromptFor(slotName);
    }

    /// <summary>Decides the next conversational move for one session.</summary>
    public DialogueTurn Advance(
        SessionState session,
        IReadOnlyList<CandidateScore> ranked,
        AmbiguityResolution ambiguity,
        ConfidenceAssessment confidence,
        LanguageSignals language,
        ISlotValidator validator,
        IReadOnlyList<Token> tokens,
        double minimumScore = 0.0)
    {
        var top = ranked.FirstOrDefault();

        // --- 1. A pending question may be answered by this utterance ---------
        if (session.State == DialogueState.AwaitingSlot && session.PendingIntentId is not null)
        {
            var answer = TryTakeAnswer(session, ranked, language, tokens, out var abandon);

            if (abandon)
            {
                ClearPending(session);
            }
            else if (answer is not null)
            {
                return ApplyAnswer(session, answer, validator, confidence);
            }
        }

        // --- 2. Pending disambiguation ---------------------------------------
        var resolvedPendingChoice = false;
        if (session.State == DialogueState.AwaitingDisambiguation)
        {
            // Negation cancels the pending choice before candidate resolution;
            // otherwise a negated command can accidentally select and execute
            // one of the previously ambiguous intents.
            if (language.IsNegated)
            {
                var rejectedIntentId = top?.Intent.Id ?? session.AmbiguityCandidates.FirstOrDefault()?.IntentId;
                session.ClearAmbiguity();
                ClearPending(session);
                return new DialogueTurn(
                    DialogueAction.Rejected,
                    rejectedIntentId,
                    "Understood: no action will be taken.",
                    null,
                    Array.Empty<IntentCandidate>(),
                    Snapshot(session),
                    false,
                    new ConfidenceAssessment(ConfidenceLevel.None, top?.Score ?? 0,
                        new[] { "utterance negates the pending choice" }));
            }

            var chosen = ResolveChoice(session, ranked);
            if (chosen is not null)
            {
                session.ClearAmbiguity();
                session.State = DialogueState.Idle;
                top = chosen;
                resolvedPendingChoice = true;
            }
        }

        // --- 3. No candidate at all ------------------------------------------
        if (top is null)
        {
            return new DialogueTurn(
                DialogueAction.None, null, null, null,
                Array.Empty<IntentCandidate>(), Snapshot(session), false, confidence);
        }

        // --- 3b. A candidate with no pattern evidence is not evidence ---------
        // Without this, "the weather is pleasant today" would open a slot
        // question for a barely-related intent. A partial pattern like
        // "set volume to" still asks: it matched the intent, it is only missing
        // the value. Pending answers and ambiguity are resolved above, so this
        // gate only applies to a new topic.
        var supported = top.Evidence.Any(e => e.Source == "pattern")
                        || top.Evidence.Any(e => e.Source == "example" && e.Weight > 0);

        if (!supported)
        {
            return new DialogueTurn(
                DialogueAction.None, null, null, null,
                Array.Empty<IntentCandidate>(), Snapshot(session), false, confidence);
        }

        // --- 4. Negated: never disambiguate, never ask, never plan ------------
        // This must run BEFORE ambiguity: "no, don't open it" is a rejection,
        // not a request to pick between two intents. A negated utterance that
        // happens to be ambiguous would otherwise produce a choice prompt.
        if (language.IsNegated)
        {
            ClearPending(session);
            session.State = DialogueState.Idle;
            return new DialogueTurn(
                DialogueAction.Rejected,
                top.Intent.Id,
                "Understood: no action will be taken.",
                null,
                Array.Empty<IntentCandidate>(),
                Snapshot(session),
                false,
                new ConfidenceAssessment(ConfidenceLevel.None, top.Score, new[] { "utterance negates this intent" }));
        }

        // --- 4b. Below the minimum score: no completion, no plan --------------
        // (moved to step 8: it must gate COMPLETION only, not the slot question,
        // because a partial pattern legitimately scores low with its value absent)

        // --- 5. Ambiguity -----------------------------------------------------
        if (ambiguity.IsAmbiguous && !resolvedPendingChoice)
        {
            session.State = DialogueState.AwaitingDisambiguation;
            session.SetAmbiguityCandidates(
                ambiguity.Candidates.Select(c => new CandidateScoreRef(c.Intent.Id, c.Intent.Name, c.Score)));
            return new DialogueTurn(
                DialogueAction.Disambiguate,
                null,
                ambiguity.Prompt,
                null,
                ambiguity.Candidates.Select(ToCandidate).ToList(),
                Snapshot(session),
                false,
                confidence);
        }

        // --- 6. A new topic clears slots collected for a different intent -----
        // Slots belong to the intent that asked for them; carrying them into an
        // unrelated sentence is what makes a stray match look complete.
        if (session.CurrentIntentId is not null &&
            !string.Equals(session.CurrentIntentId, top.Intent.Id, StringComparison.OrdinalIgnoreCase))
        {
            session.ClearSlots();
        }

        if (session.CurrentIntentId is null && !session.HasPendingQuestion)
        {
            session.ClearSlots();
        }

        MergeSlots(session, top);

        // --- 7. Missing required slots ----------------------------------------
        var missing = new List<string>();
        foreach (var required in top.Intent.RequiredSlots)
        {
            if (!session.Slots.TryGetValue(required.Name, out var raw))
            {
                missing.Add(required.Name);
                continue;
            }

            // Validate against the declared type; an invalid value is "missing".
            var value = validator.Validate(required, raw);
            if (!value.IsValid)
            {
                missing.Add(required.Name);
            }
            else
            {
                session.SetSlot(required.Name, value.Normalized ?? value.Raw);
            }
        }

        foreach (var invalid in missing)
            session.RemoveSlot(invalid);

        if (missing.Count > 0)
        {
            // Only an actionable command may trigger a slot question. Asking
            // "which application?" after "I opened notepad yesterday" or
            // "why is notepad open?" would be wrong.
            var canAsk = language.IsCommand || language.Kind == UtteranceKind.Unknown;
            if (!canAsk)
            {
                return new DialogueTurn(
                    DialogueAction.None,
                    top.Intent.Id,
                    null,
                    null,
                    Array.Empty<IntentCandidate>(),
                    Snapshot(session),
                    false,
                    confidence);
            }

            session.State = DialogueState.AwaitingSlot;
            session.PendingIntentId = top.Intent.Id;
            session.SetMissingQueue(missing);
            // Remember the assessment earned by this recognition so the completed
            // follow-up reports it instead of inventing a high score. A partial
            // pattern ("set volume to") scores below the minimum because its value
            // is absent, not because the intent is doubtful — the dialogue layer
            // records that as Medium, never as High.
            session.PendingConfidence = confidence.Level is ConfidenceLevel.None or ConfidenceLevel.Low
                ? new ConfidenceAssessment(
                    ConfidenceLevel.Medium,
                    top.Score,
                    confidence.Reasons.Append("pattern matched; awaiting required information").ToArray())
                : confidence;
            var next = session.MissingQueue[0];
            session.PendingPrompt = PromptFor(top.Intent.Id, next);

            return new DialogueTurn(
                DialogueAction.AskForSlot,
                top.Intent.Id,
                session.PendingPrompt,
                next,
                Array.Empty<IntentCandidate>(),
                Snapshot(session),
                false,
                confidence);
        }

        // --- 8. Complete ------------------------------------------------------
        // A match below the minimum score must never complete into a plan. The
        // slot question above is gated separately by pattern evidence, because a
        // partial pattern ("set volume to") scores low with its value absent.
        if (top.Score < minimumScore)
        {
            return new DialogueTurn(
                DialogueAction.None, top.Intent.Id, null, null,
                Array.Empty<IntentCandidate>(), Snapshot(session), false, confidence);
        }

        return Complete(session, top.Intent.Id, validator, isFollowUp: false, confidence);
    }

    /// <summary>
    /// Returns the utterance text when it should be consumed as the pending slot
    /// answer. Sets <paramref name="abandon"/> when the pending question must be
    /// dropped instead (the user changed subject).
    /// </summary>
    private string? TryTakeAnswer(
        SessionState session,
        IReadOnlyList<CandidateScore> ranked,
        LanguageSignals language,
        IReadOnlyList<Token> tokens,
        out bool abandon)
    {
        abandon = false;

        // A question, a conditional or a past-tense report is never a slot answer.
        if (language.IsQuestion || language.IsConditional || language.IsPastTense)
        {
            abandon = true;
            return null;
        }

        // A strong, complete match on a DIFFERENT intent is a new command.
        var other = ranked.FirstOrDefault(c =>
            !string.Equals(c.Intent.Id, session.PendingIntentId, StringComparison.OrdinalIgnoreCase) &&
            c.Score >= 0.5 &&
            c.MissingSlots.Count == 0);

        if (other is not null)
        {
            abandon = true;
            return null;
        }

        // Restating the same request means the slot is still missing: re-ask.
        // But if that match FILLED the slot we are waiting for, it is the answer.
        var same = ranked.FirstOrDefault(c =>
            string.Equals(c.Intent.Id, session.PendingIntentId, StringComparison.OrdinalIgnoreCase));

        if (same is not null && same.Score >= 0.5)
        {
            var asked = session.MissingQueue.Count > 0 ? session.MissingQueue[0] : null;
            if (asked is not null && same.Slots.TryGetValue(asked, out var filled) && filled.Length > 0)
                return filled;

            return null;
        }

        var answer = string.Join(' ', tokens.Where(t => t.IsWord || t.IsNumber).Select(t => t.Text));
        return answer.Length == 0 ? null : answer;
    }

    private DialogueTurn ApplyAnswer(
        SessionState session,
        string answer,
        ISlotValidator validator,
        ConfidenceAssessment confidence)
    {
        var slotName = session.MissingQueue[0];
        var intentId = session.PendingIntentId;

        // Validate against the slot's DECLARED type, not a generic text slot.
        var definition = _definitions.TryGetValue(intentId ?? string.Empty, out var intent) &&
                         intent.Slot(slotName) is { } declared
            ? declared
            : new SlotDefinition(slotName, SlotType.Text, true);

        var value = validator.Validate(definition, answer);
        if (!value.IsValid)
        {
            session.PendingPrompt = $"{value.Error}. {PromptFor(intentId ?? string.Empty, slotName)}";
            return new DialogueTurn(
                DialogueAction.AskForSlot,
                intentId,
                session.PendingPrompt,
                slotName,
                Array.Empty<IntentCandidate>(),
                Snapshot(session),
                true,
                new ConfidenceAssessment(ConfidenceLevel.Low, 0, new[] { value.Error ?? "invalid value" }));
        }

        session.SetSlot(slotName, value.Normalized ?? value.Raw);
        session.DequeueMissing();

        // The confidence earned when this intent was recognised, not a new one.
        var earned = session.PendingConfidence ?? new ConfidenceAssessment(
            ConfidenceLevel.Medium, 0, new[] { "follow-up answer" });

        if (session.MissingQueue.Count == 0)
        {
            session.State = DialogueState.Idle;
            session.PendingIntentId = null;
            session.PendingPrompt = null;
            session.PendingConfidence = null;
            return new DialogueTurn(
                DialogueAction.Execute,
                intentId,
                null,
                null,
                Array.Empty<IntentCandidate>(),
                Snapshot(session),
                true,
                earned with
                {
                    Reasons = earned.Reasons.Append("all required slots supplied by follow-up").ToArray()
                });
        }

        var next = session.MissingQueue[0];
        // Use the intent's own prompt for every subsequent slot, not the generic one.
        session.PendingPrompt = PromptFor(intentId ?? string.Empty, next);
        session.State = DialogueState.AwaitingSlot;
        return new DialogueTurn(
            DialogueAction.AskForSlot,
            intentId,
            session.PendingPrompt,
            next,
            Array.Empty<IntentCandidate>(),
            Snapshot(session),
            true,
            earned with { Reasons = earned.Reasons.Append("awaiting next slot").ToArray() });
    }

    /// <summary>
    /// Marks the intent resolved. Confidence is never invented here: a completed
    /// turn reports the assessment it actually earned — the recognition's own
    /// assessment for a fresh command, or the one stored when the slot was asked
    /// for on a follow-up. A below-minimum match therefore cannot become "high"
    /// just because it reached this method.
    /// </summary>
    private static DialogueTurn Complete(
        SessionState session,
        string intentId,
        ISlotValidator validator,
        bool isFollowUp,
        ConfidenceAssessment earned)
    {
        session.PreviousIntentId = session.CurrentIntentId;
        session.CurrentIntentId = intentId;
        session.State = DialogueState.ReadyForPlanning;
        session.PendingConfidence = null;

        var reason = isFollowUp
            ? "all required slots supplied by follow-up"
            : "intent resolved";

        return new DialogueTurn(
            DialogueAction.Execute,
            intentId,
            null,
            null,
            Array.Empty<IntentCandidate>(),
            Snapshot(session),
            isFollowUp,
            earned with { Reasons = earned.Reasons.Append(reason).ToArray() });
    }

    private static void MergeSlots(SessionState session, CandidateScore score)
    {
        foreach (var (key, value) in score.Slots)
            session.SetSlot(key, value);
    }

    private static void ClearPending(SessionState session)
    {
        session.SetMissingQueue(Array.Empty<string>());
        session.PendingIntentId = null;
        session.PendingPrompt = null;
        session.State = DialogueState.Idle;
    }

    private static CandidateScore? ResolveChoice(SessionState session, IReadOnlyList<CandidateScore> ranked)
    {
        foreach (var candidate in ranked)
        {
            if (session.AmbiguityCandidates.Any(a =>
                string.Equals(a.IntentId, candidate.Intent.Id, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<string, SlotValue> Snapshot(SessionState session) =>
        session.Slots.ToDictionary(
            kv => kv.Key,
            kv => new SlotValue(kv.Key, SlotType.Text, kv.Value, kv.Value, true, null),
            StringComparer.OrdinalIgnoreCase);

    private static IntentCandidate ToCandidate(CandidateScore score) =>
        new(score.Intent.Id, score.Intent.Name, score.Score, score.Evidence, score.MissingSlots);
}
