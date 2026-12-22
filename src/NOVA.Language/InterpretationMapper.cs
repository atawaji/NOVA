using CIE.Contracts;
using NOVA.Contracts.Language;
using NovaConfidenceLevel = NOVA.Contracts.Language.ConfidenceLevel;

namespace NOVA.Language;

/// <summary>
/// Pure mapping from CIE result contracts to NOVA's <see cref="InterpretationEnvelope"/>.
/// Keeping this separate from the service makes the safety rules (plan only for a
/// ready outcome, ownership of enum values) directly testable.
/// </summary>
internal static class InterpretationMapper
{
    internal static InterpretationEnvelope ToEnvelope(
        InterpretationResult result,
        string sessionId,
        string correlationId,
        IIntentEngine? engine = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        var outcome = MapOutcome(result.Outcome);
        var turn = result.Turn;
        var resolvedIntent = FindIntent(engine, result.IntentId);

        return new InterpretationEnvelope
        {
            SchemaVersion = InterpretationEnvelope.CurrentSchemaVersion,
            SessionId = sessionId,
            CorrelationId = correlationId,
            Input = result.Input,
            NormalizedText = result.NormalizedText,
            Outcome = outcome,
            IntentId = result.IntentId,
            IntentName = result.IntentName,
            Score = result.Score,
            Confidence = MapConfidence(result.Confidence),
            Candidates = result.Candidates.Select(MapCandidate).ToArray(),
            Slots = result.Slots.ToDictionary(
                pair => pair.Key,
                pair => MapSlot(pair.Value, resolvedIntent),
                StringComparer.OrdinalIgnoreCase),
            Move = turn is null ? DialogueMove.None : MapMove(turn.Action),
            Prompt = MapPrompt(turn),
            IsFollowUp = turn?.IsFollowUp ?? false,
            Language = MapLanguage(result.Language),
            ProposedPlan = MapPlan(result),
            Explanation = result.Explanation
        };
    }

    /// <summary>
    /// The engine reports collected slots with a placeholder <c>Text</c> type in
    /// some dialogue paths. The declared slot type is authoritative, so it is read
    /// from the resolved intent's definition when available.
    /// </summary>
    private static IntentDefinition? FindIntent(IIntentEngine? engine, string? intentId)
    {
        if (engine is null || string.IsNullOrEmpty(intentId)) return null;

        return engine.Intents.FirstOrDefault(i =>
            string.Equals(i.Id, intentId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Only <see cref="InterpretationOutcome.ReadyForPlanning"/> may carry a plan.
    /// If the engine ever emits a plan for another outcome it is dropped here rather
    /// than promoted to a proposal the host might act on.
    /// </summary>
    private static PlanProposal? MapPlan(InterpretationResult result)
    {
        if (result.Outcome != InterpretationOutcome.ReadyForPlanning) return null;
        return MapActionPlan(result.Plan, result.Confidence.Score);
    }

    private static PlanProposal? MapActionPlan(ActionPlan? plan, double confidence)
    {
        if (plan is null) return null;

        return new PlanProposal(
            ProposalId: plan.PlanId,
            IntentId: plan.IntentId,
            Status: MapPlanStatus(plan.Status),
            Steps: plan.Steps.Select(MapStep).ToArray(),
            Confidence: plan.Confidence,
            MissingInformation: plan.MissingInformation.ToArray(),
            Warnings: plan.Warnings.ToArray());
    }

    /// <summary>
    /// Builds a declarative envelope for an approved learned phrase that maps to an
    /// intent with no required slots. The phrase only supplies an intent hint; the
    /// plan is rebuilt from the intent definition and remains unvalidated and
    /// unexecuted.
    /// </summary>
    internal static InterpretationEnvelope ToLearnedPlanEnvelope(
        InterpretationResult original,
        string sessionId,
        string correlationId,
        IntentDefinition intent,
        ActionPlan plan)
    {
        return new InterpretationEnvelope
        {
            SchemaVersion = InterpretationEnvelope.CurrentSchemaVersion,
            SessionId = sessionId,
            CorrelationId = correlationId,
            Input = original.Input,
            NormalizedText = original.NormalizedText,
            Outcome = LanguageOutcome.ReadyForPlanning,
            IntentId = intent.Id,
            IntentName = intent.Name,
            Score = 0.5,
            Confidence = LearnedConfidence(),
            Candidates = new[]
            {
                new CandidateScore(
                    IntentId: intent.Id,
                    Name: intent.Name,
                    Score: 0.5,
                    MissingSlots: Array.Empty<string>(),
                    Evidence: new[] { new EvidenceItem("approvedLearning", 0.5, "approved learned phrase") })
            },
            Slots = new Dictionary<string, SlotSnapshot>(StringComparer.OrdinalIgnoreCase),
            Move = DialogueMove.Execute,
            Prompt = null,
            IsFollowUp = false,
            Language = MapLanguage(original.Language),
            ProposedPlan = MapActionPlan(plan, 0.5),
            Explanation = $"approved learned phrase maps the input to '{intent.Id}'"
        };
    }

    /// <summary>
    /// Builds a text-only envelope for an approved learned phrase that maps to an
    /// intent with required slots. Slots are never guessed from the phrase, so the
    /// outcome stays <see cref="LanguageOutcome.Recognized"/> with no plan.
    /// </summary>
    internal static InterpretationEnvelope ToLearnedRecognizedEnvelope(
        InterpretationResult original,
        string sessionId,
        string correlationId,
        IntentDefinition intent,
        string prompt)
    {
        var missing = intent.RequiredSlots.Select(slot => slot.Name).ToArray();
        var firstMissing = missing.Length > 0 ? missing[0] : null;
        return new InterpretationEnvelope
        {
            SchemaVersion = InterpretationEnvelope.CurrentSchemaVersion,
            SessionId = sessionId,
            CorrelationId = correlationId,
            Input = original.Input,
            NormalizedText = original.NormalizedText,
            Outcome = LanguageOutcome.Recognized,
            IntentId = intent.Id,
            IntentName = intent.Name,
            Score = 0.5,
            Confidence = LearnedConfidence(),
            Candidates = new[]
            {
                new CandidateScore(
                    IntentId: intent.Id,
                    Name: intent.Name,
                    Score: 0.5,
                    MissingSlots: missing,
                    Evidence: new[] { new EvidenceItem("approvedLearning", 0.5, "approved learned phrase") })
            },
            Slots = new Dictionary<string, SlotSnapshot>(StringComparer.OrdinalIgnoreCase),
            Move = DialogueMove.Clarify,
            Prompt = new DialoguePrompt(prompt, firstMissing, Array.Empty<PromptOption>()),
            IsFollowUp = false,
            Language = MapLanguage(original.Language),
            ProposedPlan = null,
            Explanation = $"approved learned phrase maps the input to '{intent.Id}'; required information is still missing"
        };
    }

    private static ConfidenceSnapshot LearnedConfidence() =>
        new(NovaConfidenceLevel.Medium, 0.5, new[] { "approved learned phrase" });

    private static PlanProposalStep MapStep(PlanStep step) => new(
        CapabilityId: step.Action,
        Parameters: step.Parameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
        Dependencies: step.Dependencies.ToArray(),
        Permission: step.Permission,
        Precondition: step.Precondition,
        ExpectedOutcome: step.ExpectedOutcome,
        Risk: step.Risk);

    private static CandidateScore MapCandidate(IntentCandidate candidate) => new(
        IntentId: candidate.IntentId,
        Name: candidate.Name,
        Score: candidate.Score,
        MissingSlots: candidate.MissingSlots.ToArray(),
        Evidence: candidate.Evidence
            .Select(e => new EvidenceItem(e.Source, e.Weight, e.Detail))
            .ToArray());

    private static SlotSnapshot MapSlot(SlotValue slot, IntentDefinition? resolvedIntent) => new(
        Name: slot.Name,
        TypeName: (resolvedIntent?.Slot(slot.Name)?.Type ?? slot.Type).ToString(),
        Raw: slot.Raw,
        Normalized: slot.Normalized,
        IsValid: slot.IsValid,
        Error: slot.Error);

    private static ConfidenceSnapshot MapConfidence(ConfidenceAssessment? confidence) =>
        confidence is null
            ? ConfidenceSnapshot.None
            : new ConfidenceSnapshot(
                MapConfidenceLevel(confidence.Level),
                confidence.Score,
                confidence.Reasons.ToArray());

    private static DialoguePrompt? MapPrompt(DialogueTurn? turn)
    {
        if (turn is null) return null;

        var options = turn.Action == DialogueAction.Disambiguate
            ? turn.Candidates.Select(c => new PromptOption(c.IntentId, c.Name)).ToArray()
            : Array.Empty<PromptOption>();

        if (turn.Prompt is null && options.Length == 0) return null;

        return new DialoguePrompt(
            Text: turn.Prompt ?? string.Empty,
            SlotName: turn.MissingSlot,
            Options: options);
    }

    private static LanguageSignalSnapshot MapLanguage(LanguageSignals signals) => new(
        IsNegated: signals.IsNegated,
        IsQuestion: signals.IsQuestion,
        IsCommand: signals.IsCommand,
        IsConditional: signals.IsConditional,
        IsPastTense: signals.IsPastTense,
        HasPoliteMarker: signals.HasPoliteMarker,
        UtteranceKind: signals.Kind.ToString());

    private static LanguageOutcome MapOutcome(InterpretationOutcome outcome) => outcome switch
    {
        InterpretationOutcome.Unknown => LanguageOutcome.Unknown,
        InterpretationOutcome.Recognized => LanguageOutcome.Recognized,
        InterpretationOutcome.NeedsClarification => LanguageOutcome.NeedsClarification,
        InterpretationOutcome.NeedsDisambiguation => LanguageOutcome.NeedsDisambiguation,
        InterpretationOutcome.ReadyForPlanning => LanguageOutcome.ReadyForPlanning,
        InterpretationOutcome.Rejected => LanguageOutcome.Rejected,
        _ => throw new InvalidOperationException($"Unsupported engine outcome '{outcome}'.")
    };

    private static NovaConfidenceLevel MapConfidenceLevel(CIE.Contracts.ConfidenceLevel level) => level switch
    {
        CIE.Contracts.ConfidenceLevel.None => NovaConfidenceLevel.None,
        CIE.Contracts.ConfidenceLevel.Low => NovaConfidenceLevel.Low,
        CIE.Contracts.ConfidenceLevel.Medium => NovaConfidenceLevel.Medium,
        CIE.Contracts.ConfidenceLevel.High => NovaConfidenceLevel.High,
        _ => throw new InvalidOperationException($"Unsupported engine confidence level '{level}'.")
    };

    private static DialogueMove MapMove(DialogueAction action) => action switch
    {
        DialogueAction.None => DialogueMove.None,
        DialogueAction.Execute => DialogueMove.Execute,
        DialogueAction.AskForSlot => DialogueMove.AskForSlot,
        DialogueAction.Disambiguate => DialogueMove.Disambiguate,
        DialogueAction.Clarify => DialogueMove.Clarify,
        DialogueAction.Rejected => DialogueMove.Rejected,
        _ => throw new InvalidOperationException($"Unsupported engine dialogue action '{action}'.")
    };

    private static PlanProposalStatus MapPlanStatus(PlanStatus status) => status switch
    {
        PlanStatus.Ready => PlanProposalStatus.Ready,
        PlanStatus.Incomplete => PlanProposalStatus.Incomplete,
        PlanStatus.Rejected => PlanProposalStatus.Rejected,
        _ => throw new InvalidOperationException($"Unsupported engine plan status '{status}'.")
    };
}
