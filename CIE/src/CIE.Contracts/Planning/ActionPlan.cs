namespace CIE.Contracts;

public enum PlanStatus
{
    Ready,
    Incomplete,
    Rejected
}

/// <summary>A typed, declarative step. The CIE never executes it.</summary>
public sealed record PlanStep(
    string Action,
    IReadOnlyDictionary<string, string?> Parameters,
    IReadOnlyList<string> Dependencies,
    string? Permission,
    string? Precondition,
    string? ExpectedOutcome,
    string? Risk);

/// <summary>
/// The plan contract handed to the host. NOVA must validate it against its own
/// capability registry before doing anything.
/// </summary>
public sealed record ActionPlan(
    string PlanId,
    string IntentId,
    PlanStatus Status,
    IReadOnlyList<PlanStep> Steps,
    double Confidence,
    IReadOnlyList<string> MissingInformation,
    IReadOnlyList<string> Warnings)
{
    public override string ToString() =>
        $"plan({IntentId}) [{Status}]: " + string.Join(" -> ", Steps.Select(s => s.Action));
}
