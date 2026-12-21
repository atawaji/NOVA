using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using NOVA.Contracts.Activity;

namespace NOVA.Core.Activity;

/// <summary>
/// Central privacy filter for activity and diagnostic records. Secret-looking
/// keys, credential patterns and long content are redacted before persistence.
/// </summary>
public static class ActivityRedactor
{
    /// <summary>Maximum retained target-summary length.</summary>
    public const int MaxTargetSummaryLength = 256;

    /// <summary>Maximum retained metadata entries per event.</summary>
    public const int MaxMetadataEntries = 20;

    /// <summary>Maximum retained metadata key length.</summary>
    public const int MaxMetadataKeyLength = 64;

    /// <summary>Maximum retained metadata value length.</summary>
    public const int MaxMetadataValueLength = 512;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly string[] SensitiveKeyFragments =
    [
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "credential",
        "apikey",
        "authorization",
        "cookie",
        "connectionstring",
        "privatekey",
        "accesskey",
        "sessionkey"
    ];

    private static readonly Regex BearerPattern = new(
        @"\bBearer\s+[A-Za-z0-9\-._~+/]+=*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex KnownTokenPattern = new(
        @"\b(?:sk|pk|ghp|gho|ghu|ghs|github_pat|xox[baprs]|AKIA)[A-Za-z0-9_\-]{8,}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex JwtPattern = new(
        @"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\b",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex KeyValuePattern = new(
        @"\b(password|passwd|pwd|secret|token|api[_-]?key|authorization|credential)\s*[:=]\s*[^\s,;]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex UriCredentialPattern = new(
        @"(://)[^/\s:@]+:[^/\s@]+@",
        RegexOptions.CultureInvariant,
        RegexTimeout);

    private static readonly Regex UserProfilePattern = new(
        @"\b[A-Za-z]:\\Users\\[^\\\s]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>Determines whether a metadata key name looks secret-bearing.</summary>
    /// <param name="key">Metadata key.</param>
    /// <returns>True when the value for this key must be redacted.</returns>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var normalized = key
            .ToLowerInvariant()
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal);

        return SensitiveKeyFragments.Any(fragment =>
            normalized.Contains(fragment, StringComparison.Ordinal));
    }

    /// <summary>
    /// Redacts secret-looking content and limits the text to a safe display length.
    /// </summary>
    /// <param name="text">Input text; may be null.</param>
    /// <param name="maxLength">Maximum output length.</param>
    /// <returns>Sanitized text, or <see langword="null"/> when input was null.</returns>
    public static string? RedactText(string? text, int maxLength = MaxMetadataValueLength)
    {
        if (text is null)
        {
            return null;
        }

        var sanitized = text.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\t", " ", StringComparison.Ordinal);

        sanitized = UserProfilePattern.Replace(sanitized, "%USERPROFILE%");
        sanitized = UriCredentialPattern.Replace(sanitized, "$1[REDACTED]@");
        sanitized = JwtPattern.Replace(sanitized, "[REDACTED]");
        sanitized = BearerPattern.Replace(sanitized, "Bearer [REDACTED]");
        sanitized = KnownTokenPattern.Replace(sanitized, "[REDACTED]");
        sanitized = KeyValuePattern.Replace(sanitized, "$1=[REDACTED]");

        var limit = Math.Max(1, maxLength);
        if (sanitized.Length > limit)
        {
            sanitized = limit == 1
                ? sanitized[..1]
                : string.Concat(sanitized.AsSpan(0, limit - 1), "…");
        }

        return sanitized;
    }

    internal static ActivityEvent CreateEvent(
        ActivityEventDraft draft,
        DateTimeOffset timestampUtc,
        string eventId,
        string correlationId)
    {
        var metadata = RedactMetadata(draft.Metadata);
        var actor = string.IsNullOrWhiteSpace(draft.Actor)
            ? null
            : RedactText(draft.Actor.Trim(), 64);
        var capabilityId = string.IsNullOrWhiteSpace(draft.CapabilityId)
            ? null
            : RedactText(draft.CapabilityId.Trim(), 128);
        var targetSummary = string.IsNullOrWhiteSpace(draft.TargetSummary)
            ? null
            : RedactText(draft.TargetSummary.Trim(), MaxTargetSummaryLength);
        var duration = draft.DurationMs is >= 0 ? draft.DurationMs : null;

        return new ActivityEvent(
            eventId,
            correlationId,
            timestampUtc,
            draft.Category.Trim(),
            draft.Action.Trim(),
            draft.Status,
            draft.Severity,
            actor,
            capabilityId,
            targetSummary,
            duration,
            metadata);
    }

    private static IReadOnlyDictionary<string, string>? RedactMetadata(
        IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is null || metadata.Count == 0)
        {
            return null;
        }

        var redacted = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in metadata.Take(MaxMetadataEntries))
        {
            if (redacted.Count >= MaxMetadataEntries)
            {
                break;
            }

            var key = RedactText(pair.Key, MaxMetadataKeyLength) ?? "metadata";
            if (string.IsNullOrWhiteSpace(key))
            {
                key = "metadata";
            }

            var value = IsSensitiveKey(pair.Key)
                ? "[REDACTED]"
                : RedactText(pair.Value, MaxMetadataValueLength) ?? string.Empty;
            redacted[key] = value;
        }

        return new ReadOnlyDictionary<string, string>(redacted);
    }
}
