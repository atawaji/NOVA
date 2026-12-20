using System.Globalization;
using System.Text.RegularExpressions;

namespace CIE.Contracts;

/// <summary>
/// An extracted entity. <see cref="Value"/> is the normalized, typed value;
/// <see cref="Raw"/> is the original user text; offsets point at the original input.
/// </summary>
public sealed record EntityMatch(
    string Type,
    string Raw,
    string? Value,
    int Start,
    int End,
    double Confidence,
    bool IsValid = true,
    string? ValidationError = null,
    object? Resolved = null)
{
    public int Length => End - Start;

    public int TokenStart { get; init; } = -1;

    public int TokenCount { get; init; } = 1;

    public override string ToString() => $"{Type}={Value ?? Raw}";
}

public sealed record EntityValidation(bool IsValid, string? Error, string? Normalized, object? Resolved)
{
    public static EntityValidation Valid(string? normalized = null, object? resolved = null) =>
        new(true, null, normalized, resolved);

    public static EntityValidation Invalid(string error) => new(false, error, null, null);
}

/// <summary>
/// An entity type with a recognition regex and a typed validation/normalization
/// contract. Extraction never returns an entity without running validation.
/// </summary>
public sealed class EntityTypeDefinition
{
    public required string Name { get; init; }

    public required Regex Pattern { get; init; }

    /// <summary>Higher priority wins when two entities overlap.</summary>
    public int Priority { get; init; } = 0;

    /// <summary>Maps raw text to a typed value; returns invalid when it cannot.</summary>
    public Func<string, EntityValidation> Validator { get; init; } = raw => EntityValidation.Valid(raw);

    public static EntityTypeDefinition Create(string name, string pattern, Func<string, EntityValidation>? validator = null, int priority = 0) =>
        new()
        {
            Name = name,
            Pattern = new Regex(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            Validator = validator ?? (raw => EntityValidation.Valid(raw)),
            Priority = priority
        };
}

/// <summary>The built-in entity catalogue (Module 5).</summary>
public static class BuiltInEntities
{
    public const string Number = "number";
    public const string Decimal = "decimal";
    public const string Percentage = "percentage";
    public const string Date = "date";
    public const string Time = "time";
    public const string Duration = "duration";
    public const string Email = "email";
    public const string Url = "url";
    public const string FileName = "filename";
    public const string Application = "application";
    public const string Folder = "folder";
    public const string Person = "person";
    public const string Location = "location";

    public static IReadOnlyList<EntityTypeDefinition> All { get; } = new[]
    {
        EntityTypeDefinition.Create(Number, @"\b\d+\b",
            raw => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? EntityValidation.Valid(n.ToString(CultureInfo.InvariantCulture), n)
                : EntityValidation.Invalid("not an integer"), priority: 1),

        EntityTypeDefinition.Create(Decimal, @"\b\d+\.\d+\b",
            raw => double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? EntityValidation.Valid(d.ToString("0.###", CultureInfo.InvariantCulture), d)
                : EntityValidation.Invalid("not a decimal"), priority: 3),

        EntityTypeDefinition.Create(Percentage, @"\b\d+(?:\.\d+)?\s?%",
            raw =>
            {
                var digits = raw.TrimEnd('%', ' ');
                return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)
                    ? EntityValidation.Valid(p.ToString("0.###", CultureInfo.InvariantCulture), p)
                    : EntityValidation.Invalid("not a percentage");
            }, priority: 4),

        EntityTypeDefinition.Create(Duration, @"\b\d+\s?(?:seconds?|secs?|minutes?|mins?|hours?|hrs?|days?|weeks?)\b",
            raw =>
            {
                var m = Regex.Match(raw, @"(\d+)\s?(\w+)");
                if (!m.Success) return EntityValidation.Invalid("unparsable duration");

                var amount = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var unit = m.Groups[2].Value.ToLowerInvariant();
                var seconds = unit.StartsWith("sec") ? amount
                    : unit.StartsWith("min") ? amount * 60
                    : unit.StartsWith("h") ? amount * 3600
                    : unit.StartsWith("d") ? amount * 86400
                    : amount * 604800;

                return EntityValidation.Valid(TimeSpan.FromSeconds(seconds).ToString(), TimeSpan.FromSeconds(seconds));
            }, priority: 5),

        EntityTypeDefinition.Create(Time, @"\b\d{1,2}:\d{2}(?::\d{2})?\s?(?:am|pm)?\b",
            raw => TimeSpan.TryParse(raw.Replace(" ", "").TrimEnd('a', 'm', 'p'), CultureInfo.InvariantCulture, out var t)
                ? EntityValidation.Valid(t.ToString(), t)
                : EntityValidation.Invalid("not a time"), priority: 5),

        EntityTypeDefinition.Create(Date, @"\b\d{4}-\d{1,2}-\d{1,2}\b|\b\d{1,2}/\d{1,2}/\d{2,4}\b",
            raw => DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? EntityValidation.Valid(d.ToString("yyyy-MM-dd"), d)
                : EntityValidation.Invalid("not a date"), priority: 5),

        EntityTypeDefinition.Create(Email, @"\b[\w.+-]+@[\w-]+\.[\w.-]+\b",
            raw => raw.Contains('@') && raw.Contains('.') && !raw.StartsWith('@') && !raw.EndsWith('.')
                ? EntityValidation.Valid(raw.ToLowerInvariant(), raw.ToLowerInvariant())
                : EntityValidation.Invalid("invalid email"), priority: 6),

        EntityTypeDefinition.Create(Url, @"\bhttps?://[^\s]+\b",
            raw => Uri.TryCreate(raw, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https")
                ? EntityValidation.Valid(uri.ToString(), uri)
                : EntityValidation.Invalid("invalid url"), priority: 6),

        EntityTypeDefinition.Create(FileName, @"\b[\w\- ]+\.(?:txt|md|json|xml|csv|pdf|docx?|xlsx?|pptx?|png|jpe?g|gif|zip|exe|dll|cs|js|ts|py)\b",
            raw => raw.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                ? EntityValidation.Valid(raw, raw)
                : EntityValidation.Invalid("invalid file name"), priority: 7),

        EntityTypeDefinition.Create(Folder, @"\b(?:[A-Za-z]:\\|\\)[^\s]+",
            raw => raw.Length > 1 ? EntityValidation.Valid(raw, raw) : EntityValidation.Invalid("invalid folder"), priority: 7)
    };
}
