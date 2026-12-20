using System.Globalization;
using CIE.Contracts;

namespace CIE.Entities.Validation;

/// <summary>
/// Validates a raw slot answer against its declared <see cref="SlotType"/>.
/// This is what stops arbitrary text from filling a typed slot.
/// </summary>
public interface ISlotValidator
{
    SlotValue Validate(SlotDefinition definition, string raw);
}

public sealed class SlotValidator : ISlotValidator
{
    /// <summary>Words that name a slot's category rather than a value.</summary>
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "application", "app", "program", "file", "document", "folder", "directory",
        "something", "anything", "thing", "it", "that", "this", "one", "some"
    };

    public SlotValue Validate(SlotDefinition definition, string raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return new SlotValue(definition.Name, definition.Type, trimmed, null, false, "empty value");

        // A generic placeholder is not a value: "open an application" must ask
        // which application rather than filling the slot with "application".
        if (Placeholders.Contains(trimmed) ||
            string.Equals(trimmed, definition.Name, StringComparison.OrdinalIgnoreCase))
        {
            return new SlotValue(definition.Name, definition.Type, trimmed, null, false,
                $"please name a specific {definition.Name}");
        }

        if (definition.AllowedValues is { Count: > 0 })
        {
            var allowed = definition.AllowedValues.FirstOrDefault(v =>
                string.Equals(v, trimmed, StringComparison.OrdinalIgnoreCase));
            if (allowed is null)
                return new SlotValue(definition.Name, definition.Type, trimmed, null, false,
                    $"expected one of: {string.Join(", ", definition.AllowedValues)}");

            return new SlotValue(definition.Name, definition.Type, trimmed, allowed, true, null);
        }

        var (ok, normalized, error) = Normalize(definition.Type, trimmed);
        if (!ok)
            return new SlotValue(definition.Name, definition.Type, trimmed, null, false, error);

        if (definition.Validator is not null && !definition.Validator(normalized ?? trimmed))
            return new SlotValue(definition.Name, definition.Type, trimmed, normalized, false, "failed custom validation");

        return new SlotValue(definition.Name, definition.Type, trimmed, normalized, true, null);
    }

    private static (bool Ok, string? Normalized, string? Error) Normalize(SlotType type, string raw) => type switch
    {
        SlotType.Text => (true, raw, null),
        SlotType.Custom => (true, raw, null),
        SlotType.Application => (true, raw, null),
        SlotType.FilePath => (raw.Length > 0, raw, raw.Length > 0 ? null : "invalid path"),
        SlotType.Number => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? (true, n.ToString(CultureInfo.InvariantCulture), null)
            : (false, null, "expected a whole number"),
        SlotType.Decimal => double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? (true, d.ToString("0.###", CultureInfo.InvariantCulture), null)
            : (false, null, "expected a decimal number"),
        SlotType.Boolean => ParseBoolean(raw),
        SlotType.Date => DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
            ? (true, dt.ToString("yyyy-MM-dd"), null)
            : (false, null, "expected a date"),
        SlotType.Time => TimeSpan.TryParse(raw, CultureInfo.InvariantCulture, out var ts)
            ? (true, ts.ToString(), null)
            : (false, null, "expected a time"),
        SlotType.Duration => ParseDuration(raw),
        SlotType.Email => raw.Contains('@') && raw.Contains('.')
            ? (true, raw.ToLowerInvariant(), null)
            : (false, null, "expected an email address"),
        SlotType.Url => Uri.TryCreate(raw, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https")
            ? (true, uri.ToString(), null)
            : (false, null, "expected a URL"),
        _ => (true, raw, null)
    };

    private static (bool, string?, string?) ParseBoolean(string raw) => raw.ToLowerInvariant() switch
    {
        "yes" or "y" or "true" or "sure" or "ok" or "okay" => (true, "true", null),
        "no" or "n" or "false" or "nope" => (true, "false", null),
        _ => (false, null, "expected yes or no")
    };

    private static (bool, string?, string?) ParseDuration(string raw)
    {
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length == 0) return (false, null, "expected a duration");

        var amount = int.Parse(digits, CultureInfo.InvariantCulture);
        var lower = raw.ToLowerInvariant();
        var seconds = lower.Contains("sec") ? amount
            : lower.Contains("min") ? amount * 60
            : lower.Contains("hour") || lower.Contains("hr") ? amount * 3600
            : lower.Contains("day") ? amount * 86400
            : lower.Contains("week") ? amount * 604800
            : amount;

        return (true, TimeSpan.FromSeconds(seconds).ToString(), null);
    }
}
