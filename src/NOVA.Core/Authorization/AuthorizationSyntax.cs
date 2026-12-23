using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NOVA.Contracts.Authorization;
using NOVA.Contracts.Capabilities;
using NOVA.Contracts.Execution;

namespace NOVA.Core.Authorization;

/// <summary>
/// Shared validation, classification and safe-text helpers for authorization,
/// permission grants and exact-plan confirmation previews.
/// </summary>
internal static class AuthorizationSyntax
{
    private static readonly Regex PermissionPattern = new(
        "^[a-z][a-z0-9_-]*(\\.[a-z0-9][a-z0-9_-]*)+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex PlanHashPattern = new(
        "^[0-9a-f]{64}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex TokenPattern = new(
        "^[A-Za-z0-9_-]{20,256}$",
        RegexOptions.CultureInvariant);

    private static readonly HashSet<string> PrivilegedSegments = new(StringComparer.Ordinal)
    {
        "elevation",
        "elevated",
        "elevate",
        "privilege",
        "privileged",
        "admin",
        "administrator",
        "sudo",
        "root",
        "uac",
        "runas",
        "credential",
        "credentials",
        "secret",
        "secrets",
        "impersonate",
        "impersonation"
    };

    private static readonly string[] PrivilegedFragments =
    [
        "elevat",
        "privileg",
        "admin",
        "sudo",
        "uac",
        "runas",
        "credential",
        "secret",
        "impersonat"
    ];

    private static readonly string[] ElevationKeyFragments =
    [
        "elevat",
        "privileg",
        "admin",
        "sudo",
        "uac",
        "runas",
        "impersonat"
    ];

    private static readonly HashSet<string> ElevationContextKeys = new(StringComparer.Ordinal)
    {
        "elevation",
        "elevated",
        "requestelevation",
        "elevate",
        "privilege",
        "privileged",
        "admin",
        "administrator",
        "runasadministrator",
        "runasadmin",
        "sudo",
        "uac"
    };

    private static readonly HashSet<string> FalseValues = new(StringComparer.Ordinal)
    {
        "",
        "0",
        "false",
        "no",
        "off",
        "n",
        "disabled",
        "none"
    };

    public static bool IsValidPermission(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= AuthorizationContract.MaxPermissionLength
        && PermissionPattern.IsMatch(value);

    public static bool IsValidPlanHash(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length == 64
        && PlanHashPattern.IsMatch(value);

    public static bool IsValidTokenSyntax(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= AuthorizationContract.MaxConfirmationTokenLength
        && TokenPattern.IsMatch(value);

    public static bool IsPrivilegedPermission(string? permission)
    {
        if (!IsValidPermission(permission))
        {
            return false;
        }

        return permission!
            .Split(['.', '_', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => PrivilegedSegments.Contains(segment)
                || PrivilegedFragments.Any(fragment =>
                    segment.Contains(fragment, StringComparison.Ordinal)));
    }

    public static string NormalizePrincipal(string? value) => (value ?? string.Empty).Trim();

    public static bool IsValidPrincipal(string? value)
    {
        var normalized = NormalizePrincipal(value);
        if (normalized.Length == 0 || normalized.Length > AuthorizationContract.MaxPrincipalIdLength)
        {
            return false;
        }

        foreach (var character in normalized)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    public static string SanitizeActor(string? value, string fallback)
    {
        var normalized = NormalizePrincipal(value);
        if (normalized.Length == 0)
        {
            return fallback;
        }

        var builder = new StringBuilder(Math.Min(normalized.Length, 100));
        foreach (var character in normalized)
        {
            if (builder.Length >= 100)
            {
                break;
            }

            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        var sanitized = builder.ToString().Trim();
        return sanitized.Length == 0 ? fallback : sanitized;
    }

    public static string SanitizeCode(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 64)
        {
            return fallback;
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character)
                && character is not '_' and not '.' and not '-')
            {
                return fallback;
            }
        }

        return trimmed;
    }

    public static string SanitizeMessage(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var builder = new StringBuilder(Math.Min(value.Length, 240));
        foreach (var character in value)
        {
            if (builder.Length >= 240)
            {
                break;
            }

            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        var sanitized = builder.ToString().Trim();
        return sanitized.Length == 0 ? fallback : sanitized;
    }

    public static string SafePreviewText(string? value, string fallback, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        var truncated = false;
        foreach (var character in value)
        {
            if (builder.Length >= maxLength)
            {
                truncated = true;
                break;
            }

            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        var sanitized = builder.ToString().Trim();
        if (sanitized.Length == 0)
        {
            return fallback;
        }

        if (truncated)
        {
            if (sanitized.Length >= maxLength)
            {
                sanitized = sanitized[..(maxLength - 3)];
            }

            sanitized = sanitized.TrimEnd() + "...";
        }

        return sanitized;
    }

    public static bool RequiresConfirmation(ValidatedPlan plan) =>
        plan.RequiresConfirmation
        || plan.Steps.Any(step =>
            step.Descriptor.RequiresConfirmation
            || step.Descriptor.Risk != CapabilityRiskLevel.ReadOnly);

    public static bool ContainsElevationContext(IReadOnlyDictionary<string, string>? context)
    {
        if (context is null || context.Count == 0)
        {
            return false;
        }

        foreach (var pair in context)
        {
            if (pair.Key is null)
            {
                continue;
            }

            var normalizedKey = NormalizeContextKey(pair.Key);
            if (!ElevationContextKeys.Contains(normalizedKey)
                && !ElevationKeyFragments.Any(fragment =>
                    normalizedKey.Contains(fragment, StringComparison.Ordinal)))
            {
                continue;
            }

            var value = (pair.Value ?? string.Empty).Trim().ToLowerInvariant();
            if (!FalseValues.Contains(value))
            {
                return true;
            }
        }

        return false;
    }

    public static string DescribeReversibility(ConfirmationReversibility reversibility) =>
        reversibility == ConfirmationReversibility.NoSideEffect
            ? "Read-only; no side effect expected."
            : "Side effects may not be reversible; no automatic rollback is guaranteed.";

    public static string FormatConsequences(CapabilityRiskLevel risk) => risk switch
    {
        CapabilityRiskLevel.ReadOnly =>
            "Read-only inspection; expected to have no persistent side effects.",
        CapabilityRiskLevel.LowImpactWrite =>
            "Low-impact change; may modify application or user data. No automatic rollback is guaranteed.",
        CapabilityRiskLevel.Moderate =>
            "Moderate change; may move or alter data or system settings. No automatic rollback is guaranteed.",
        CapabilityRiskLevel.HighImpact =>
            "High-impact change; may permanently alter or delete data or system state. No automatic rollback is guaranteed.",
        CapabilityRiskLevel.Restricted =>
            "Restricted operation; policy denies this action.",
        _ => "Unknown risk classification; policy denies this action."
    };

    public static string FormatParameterValue(PlanParameterValue? value)
    {
        if (value is null)
        {
            return "(none)";
        }

        return value.Kind switch
        {
            PlanParameterKind.String => value.StringValue ?? "(none)",
            PlanParameterKind.Boolean => value.BooleanValue == true ? "true" : "false",
            PlanParameterKind.Integer => value.IntegerValue?.ToString(CultureInfo.InvariantCulture) ?? "(none)",
            _ => "(unknown)"
        };
    }

    private static string NormalizeContextKey(string key)
    {
        var builder = new StringBuilder(key.Length);
        foreach (var character in key)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }
}
