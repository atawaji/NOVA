using NOVA.Contracts.Conversation;
using NOVA.Contracts.Language;

namespace NOVA.Core.Conversation;

/// <summary>
/// Pure translation from deterministic language interpretation envelopes into
/// conversation surface entries. It never executes, approves or persists
/// anything, and it keeps plain assistant text replies separate from structured
/// declarative proposed-operation cards.
/// </summary>
internal static class ConversationResponseBuilder
{
    internal static ConversationActionCard? BuildActionCard(InterpretationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (envelope.Outcome != LanguageOutcome.ReadyForPlanning || envelope.ProposedPlan is null)
        {
            return null;
        }

        var plan = envelope.ProposedPlan;
        var steps = plan.Steps
            .Select(step => new ConversationActionStep(
                CapabilityId: step.CapabilityId,
                Parameters: CopyParameters(step.Parameters),
                Dependencies: step.Dependencies.ToArray(),
                ClaimedPermission: step.Permission,
                ClaimedRisk: step.Risk,
                Precondition: step.Precondition,
                ExpectedOutcome: step.ExpectedOutcome))
            .ToArray();

        return new ConversationActionCard(
            ProposalId: plan.ProposalId,
            IntentId: envelope.IntentId ?? plan.IntentId,
            IntentName: envelope.IntentName,
            Status: plan.Status,
            Steps: steps,
            Confidence: plan.Confidence,
            MissingInformation: plan.MissingInformation.ToArray(),
            Warnings: plan.Warnings.ToArray());
    }

    internal static string BuildAssistantReply(InterpretationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return envelope.Outcome switch
        {
            LanguageOutcome.Unknown =>
                "I could not match that message to a known intent. No operation was proposed.",
            LanguageOutcome.Recognized => BuildRecognizedReply(envelope),
            LanguageOutcome.NeedsClarification =>
                BuildClarificationReply(envelope),
            LanguageOutcome.NeedsDisambiguation =>
                BuildDisambiguationReply(envelope),
            LanguageOutcome.Rejected =>
                $"I will not act on that request: {RejectionReason(envelope)} No operation was proposed.",
            LanguageOutcome.ReadyForPlanning => BuildReadyReply(envelope),
            _ => "No operation was proposed."
        };
    }

    private static string BuildRecognizedReply(InterpretationEnvelope envelope)
    {
        var detail = string.IsNullOrWhiteSpace(envelope.Prompt?.Text)
            ? "The message is not an actionable command."
            : envelope.Prompt!.Text.Trim();
        return $"I recognized {IntentLabel(envelope)}. {detail} No operation was proposed.";
    }

    private static string BuildClarificationReply(InterpretationEnvelope envelope)
    {
        var question = string.IsNullOrWhiteSpace(envelope.Prompt?.Text)
            ? "More information is needed."
            : envelope.Prompt!.Text.Trim();

        var reply = $"Clarification needed: {question}";

        if (!string.IsNullOrWhiteSpace(envelope.Prompt?.SlotName)
            && envelope.Slots.TryGetValue(envelope.Prompt!.SlotName, out var slot)
            && !slot.IsValid)
        {
            var error = string.IsNullOrWhiteSpace(slot.Error)
                ? "the supplied value was not valid"
                : slot.Error.Trim();
            reply += $" Validation: {error}";
        }

        return reply + " No operation was proposed.";
    }

    private static string BuildDisambiguationReply(InterpretationEnvelope envelope)
    {
        var reply = "More than one intent matches that message.";
        if (!string.IsNullOrWhiteSpace(envelope.Prompt?.Text))
        {
            reply += $" {envelope.Prompt.Text.Trim()}";
        }

        var options = envelope.Prompt?.Options
            .Select(option => option.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();
        if (options is { Length: > 0 })
        {
            reply += $" Options: {string.Join(", ", options)}.";
        }

        return reply + " Reply with a phrase that clearly matches one option. No operation was proposed.";
    }

    private static string BuildReadyReply(InterpretationEnvelope envelope)
    {
        if (BuildActionCard(envelope) is null)
        {
            return "The request is ready for planning, but no declarative proposal was supplied. No operation was proposed.";
        }

        return "I prepared a proposed operation shown in the action card below. It has NOT been executed; "
            + "capability registry validation, authorization and exact-plan confirmation are still required before anything can run.";
    }

    private static string RejectionReason(InterpretationEnvelope envelope)
    {
        if (!string.IsNullOrWhiteSpace(envelope.Prompt?.Text))
        {
            return envelope.Prompt.Text.Trim();
        }

        if (!string.IsNullOrWhiteSpace(envelope.Explanation))
        {
            return envelope.Explanation.Trim();
        }

        return "The request was rejected.";
    }

    private static string IntentLabel(InterpretationEnvelope envelope)
    {
        var hasName = !string.IsNullOrWhiteSpace(envelope.IntentName);
        var hasId = !string.IsNullOrWhiteSpace(envelope.IntentId);

        if (hasName && hasId)
        {
            return $"\"{envelope.IntentName}\" ({envelope.IntentId})";
        }

        if (hasName)
        {
            return $"\"{envelope.IntentName}\"";
        }

        return hasId ? envelope.IntentId! : "the intent";
    }

    private static IReadOnlyDictionary<string, string?> CopyParameters(
        IReadOnlyDictionary<string, string?> parameters)
    {
        var copy = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in parameters)
        {
            copy[pair.Key] = pair.Value;
        }

        return copy;
    }
}
