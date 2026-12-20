using System.Text.Json;
using System.Text.Json.Serialization;
using CIE.Contracts;

namespace CIE.Planning.Plans;

public interface IActionPlanner
{
    ActionPlan Build(IntentDefinition intent, IReadOnlyDictionary<string, string> slots, double confidence);
}

/// <summary>
/// Builds a plan from an intent definition. A plan is only "Ready" when every
/// required slot is present; otherwise it is "Incomplete" and lists what is
/// missing, so the host never receives a half-formed command.
/// </summary>
public sealed class ActionPlanner : IActionPlanner
{
    public ActionPlan Build(IntentDefinition intent, IReadOnlyDictionary<string, string> slots, double confidence)
    {
        var warnings = new List<string>();
        var missing = intent.RequiredSlots
            .Where(s => !slots.ContainsKey(s.Name))
            .Select(s => s.Name)
            .ToList();

        var definitions = intent.Steps.Count > 0
            ? intent.Steps
            : new[] { PlanStepDefinition.For(intent.Id) };

        var steps = definitions.Select(definition =>
        {
            var parameters = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in definition.Inputs)
                parameters[input] = slots.TryGetValue(input, out var value) ? value : null;

            return new PlanStep(
                definition.Action,
                parameters,
                definition.DependsOn ?? Array.Empty<string>(),
                definition.Permission,
                definition.Precondition,
                definition.ExpectedOutcome,
                definition.Risk);
        }).ToList();

        var status = missing.Count == 0 ? PlanStatus.Ready : PlanStatus.Incomplete;
        if (missing.Count > 0)
            warnings.Add($"missing required information: {string.Join(", ", missing)}");

        return new ActionPlan(
            PlanId: $"{intent.Id}-{Guid.NewGuid():N}"[..Math.Min(40, intent.Id.Length + 33)],
            IntentId: intent.Id,
            Status: status,
            Steps: steps,
            Confidence: confidence,
            MissingInformation: missing,
            Warnings: warnings);
    }

    // --- serialization -----------------------------------------------------

    private sealed class PlanDto
    {
        [JsonPropertyName("planId")] public string PlanId { get; set; } = "";
        [JsonPropertyName("intent")] public string Intent { get; set; } = "";
        [JsonPropertyName("status")] public string Status { get; set; } = "ready";
        [JsonPropertyName("confidence")] public double Confidence { get; set; }
        [JsonPropertyName("missing")] public List<string> Missing { get; set; } = new();
        [JsonPropertyName("steps")] public List<StepDto> Steps { get; set; } = new();
    }

    private sealed class StepDto
    {
        [JsonPropertyName("action")] public string Action { get; set; } = "";
        [JsonPropertyName("parameters")] public Dictionary<string, string?> Parameters { get; set; } = new();
        [JsonPropertyName("dependsOn")] public List<string> DependsOn { get; set; } = new();
        [JsonPropertyName("permission")] public string? Permission { get; set; }
        [JsonPropertyName("risk")] public string? Risk { get; set; }
    }

    public static string Serialize(ActionPlan plan)
    {
        var dto = new PlanDto
        {
            PlanId = plan.PlanId,
            Intent = plan.IntentId,
            Status = plan.Status.ToString().ToLowerInvariant(),
            Confidence = plan.Confidence,
            Missing = plan.MissingInformation.ToList(),
            Steps = plan.Steps.Select(s => new StepDto
            {
                Action = s.Action,
                Parameters = new Dictionary<string, string?>(s.Parameters),
                DependsOn = s.Dependencies.ToList(),
                Permission = s.Permission,
                Risk = s.Risk
            }).ToList()
        };

        return JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
    }
}
