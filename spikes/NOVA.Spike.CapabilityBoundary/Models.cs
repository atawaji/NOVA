using System.Security.Cryptography;
using System.Text.Json;
using NOVA.Contracts.Language;

namespace NOVA.Spike.CapabilityBoundary;

public enum RiskLevel
{
    ReadOnly,
    Mutating,
}

public enum CapabilityParameterType
{
    String,
    Boolean,
    Integer,
}

public enum BoundaryStatus
{
    Succeeded,
    Rejected,
    Denied,
    Cancelled,
    Failed,
}

public sealed record CapabilityParameter(
    string Name,
    CapabilityParameterType Type,
    bool Required,
    int? MinLength = null,
    int? MaxLength = null,
    int? Min = null,
    int? Max = null);

public sealed record CapabilityDescriptor(
    string Id,
    string Version,
    RiskLevel Risk,
    IReadOnlyList<string> RequiredPermissions,
    bool RequiresConfirmation,
    bool IsIdempotent,
    IReadOnlyList<CapabilityParameter> Parameters);

public sealed record ProposedStep(
    string CapabilityId,
    IReadOnlyDictionary<string, object?> Parameters);

public sealed record ProposedPlan(IReadOnlyList<ProposedStep> Steps)
{
    public static ProposedPlan FromLanguageProposal(PlanProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var steps = proposal.Steps
            .Select(step => new ProposedStep(
                step.CapabilityId,
                step.Parameters.ToDictionary(pair => pair.Key, pair => (object?)pair.Value, StringComparer.Ordinal)))
            .ToArray();
        return new ProposedPlan(steps);
    }
}

public sealed record ValidatedStep(
    int Index,
    CapabilityDescriptor Descriptor,
    IReadOnlyDictionary<string, object?> Parameters);

public sealed record ValidatedPlan(
    string PlanHash,
    IReadOnlyList<ValidatedStep> Steps)
{
    public bool RequiresConfirmation => Steps.Any(step => step.Descriptor.RequiresConfirmation);

    public IReadOnlySet<string> RequiredPermissions =>
        Steps.SelectMany(step => step.Descriptor.RequiredPermissions).ToHashSet(StringComparer.Ordinal);
}

public sealed record PlanValidationResult(
    bool Success,
    ValidatedPlan? Plan,
    IReadOnlyList<string> Errors)
{
    public static PlanValidationResult Valid(ValidatedPlan plan) => new(true, plan, Array.Empty<string>());

    public static PlanValidationResult Invalid(params string[] errors) => new(false, null, errors);
}

public sealed record AuthorizationContext(
    string PrincipalId,
    IReadOnlySet<string> GrantedPermissions);

public sealed record AuthorizationDecision(
    bool Allowed,
    string ReasonCode,
    IReadOnlyList<string> MissingPermissions)
{
    public static AuthorizationDecision Grant() => new(true, "authorized", Array.Empty<string>());

    public static AuthorizationDecision Deny(params string[] missingPermissions) =>
        new(false, "authorization_denied", missingPermissions);
}

public sealed record ConfirmationRecord(
    string ConfirmationId,
    string PlanHash,
    string PrincipalId,
    DateTimeOffset IssuedUtc,
    DateTimeOffset ExpiresUtc,
    bool Consumed,
    DateTimeOffset? ConsumedUtc);

public sealed record StepOutput(
    string CapabilityId,
    IReadOnlyDictionary<string, object?> Data);

public sealed record ExecutionResult(
    BoundaryStatus Status,
    string? ErrorCode,
    string? SafeMessage,
    IReadOnlyList<StepOutput> Outputs)
{
    public static ExecutionResult Succeeded(IReadOnlyList<StepOutput> outputs) =>
        new(BoundaryStatus.Succeeded, null, null, outputs);

    public static ExecutionResult Rejected(string errorCode, string safeMessage) =>
        new(BoundaryStatus.Rejected, errorCode, safeMessage, Array.Empty<StepOutput>());

    public static ExecutionResult Denied(string errorCode, string safeMessage) =>
        new(BoundaryStatus.Denied, errorCode, safeMessage, Array.Empty<StepOutput>());

    public static ExecutionResult Cancelled(string safeMessage) =>
        new(BoundaryStatus.Cancelled, "cancelled", safeMessage, Array.Empty<StepOutput>());

    public static ExecutionResult Failed(string safeMessage) =>
        new(BoundaryStatus.Failed, "execution_failed", safeMessage, Array.Empty<StepOutput>());
}

public sealed record AuditEvent(
    string EventId,
    DateTimeOffset TimestampUtc,
    string CorrelationId,
    string PrincipalId,
    string Action,
    string Outcome,
    string? CapabilityId,
    string? PlanHash,
    string? ReasonCode);

public sealed class AuditLog
{
    private readonly List<AuditEvent> _events = new();
    private readonly object _gate = new();

    public IReadOnlyList<AuditEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return _events.ToArray();
            }
        }
    }

    public void Record(
        string correlationId,
        string principalId,
        string action,
        string outcome,
        string? capabilityId = null,
        string? planHash = null,
        string? reasonCode = null)
    {
        var auditEvent = new AuditEvent(
            Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow,
            correlationId,
            string.IsNullOrWhiteSpace(principalId) ? "anonymous" : principalId,
            action,
            outcome,
            capabilityId,
            planHash,
            reasonCode);
        lock (_gate)
        {
            _events.Add(auditEvent);
        }
    }
}

public static class PlanHasher
{
    /// <summary>
    /// Computes a canonical SHA-256 plan hash. The encoding is JSON with fixed field order,
    /// ordinal-sorted parameters and an explicit type tag per value so that delimiters,
    /// parameter order and textual/numeric/boolean lookalikes cannot collide.
    /// </summary>
    public static string Compute(IReadOnlyList<ValidatedStep> steps)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var step in steps.OrderBy(s => s.Index))
            {
                writer.WriteStartObject();
                writer.WriteNumber("index", step.Index);
                writer.WriteString("capabilityId", step.Descriptor.Id);
                writer.WriteString("capabilityVersion", step.Descriptor.Version);
                writer.WriteBoolean("requiresConfirmation", step.Descriptor.RequiresConfirmation);
                writer.WriteNumber("risk", (int)step.Descriptor.Risk);
                writer.WriteStartArray("permissions");
                foreach (var permission in step.Descriptor.RequiredPermissions.OrderBy(p => p, StringComparer.Ordinal))
                {
                    writer.WriteStringValue(permission);
                }
                writer.WriteEndArray();
                writer.WriteStartArray("parameters");
                foreach (var parameter in step.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", parameter.Key);
                    WriteTypedValue(writer, parameter.Value);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        return Convert.ToHexString(SHA256.HashData(buffer.ToArray())).ToLowerInvariant();
    }

    private static void WriteTypedValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case string text:
                writer.WriteString("type", "string");
                writer.WriteString("value", text);
                break;
            case bool flag:
                writer.WriteString("type", "boolean");
                writer.WriteBoolean("value", flag);
                break;
            case int number:
                writer.WriteString("type", "integer");
                writer.WriteNumber("value", number);
                break;
            default:
                throw new InvalidOperationException("Validated plan parameters must be string, boolean or integer.");
        }
    }
}
