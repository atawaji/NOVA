using CIE.Contracts;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CIE.Vocabulary.Synonyms;

public interface ISynonymDictionary
{
    /// <summary>All surface forms of a canonical word or phrase (includes the canonical itself).</summary>
    IReadOnlyList<string> Variants(string wordOrPhrase);

    /// <summary>The canonical form for a surface form, or null when unmapped.</summary>
    string? Canonical(string wordOrPhrase);

    bool AreSynonyms(string a, string b);

    VocabularyLoadReport Add(SynonymMapping mapping);

    VocabularyLoadReport AddRange(IEnumerable<SynonymMapping> mappings);

    bool Enable(string canonical, bool enabled);

    IReadOnlyList<SynonymMapping> Mappings { get; }

    string ExportJson();

    VocabularyLoadReport ImportJson(string json);
}

/// <summary>
/// Bidirectional-capable synonym graph. Lookups are O(1) via a surface-form
/// index; multi-word phrases are matched longest-first by callers.
/// </summary>
public sealed class SynonymDictionary : ISynonymDictionary
{
    private readonly Dictionary<string, SynonymMapping> _byCanonical;
    private readonly Dictionary<string, HashSet<string>> _surfaceToCanonical;
    private readonly VocabularyOptions _options;
    private readonly List<VocabularyConflict> _conflicts = new();

    public SynonymDictionary(VocabularyOptions? options = null)
    {
        _options = options ?? VocabularyOptions.Default;
        var comparer = _options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        _byCanonical = new Dictionary<string, SynonymMapping>(comparer);
        _surfaceToCanonical = new Dictionary<string, HashSet<string>>(comparer);
    }

    public IReadOnlyList<SynonymMapping> Mappings => _byCanonical.Values.ToList();

    public IReadOnlyList<VocabularyConflict> Conflicts => _conflicts;

    public VocabularyLoadReport Add(SynonymMapping mapping)
    {
        if (string.IsNullOrWhiteSpace(mapping.Canonical))
            return new VocabularyLoadReport(0, 1, Array.Empty<VocabularyConflict>(), new[] { "empty canonical" });

        var canonical = mapping.Canonical.Trim();
        var warnings = new List<string>();
        var conflicts = new List<VocabularyConflict>();

        if (_byCanonical.TryGetValue(canonical, out var existing))
        {
            // Merge: keep the union of alternatives, preserve the original direction.
            var merged = existing.Alternatives
                .Concat(mapping.Alternatives)
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var updated = existing with { Alternatives = merged, Enabled = existing.Enabled || mapping.Enabled };
            _byCanonical[canonical] = updated;
            Index(updated);
            return new VocabularyLoadReport(1, 0, Array.Empty<VocabularyConflict>(), warnings);
        }

        if (_options.DetectConflicts)
        {
            // A new canonical that is already an alternative elsewhere would make
            // one word mean two things: report it instead of silently winning.
            if (_surfaceToCanonical.TryGetValue(canonical, out var owners))
            {
                foreach (var owner in owners)
                {
                    if (string.Equals(owner, canonical, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!_byCanonical.TryGetValue(owner, out var ownerMapping)) continue;

                    var conflict = new VocabularyConflict(canonical, canonical, ownerMapping.Domain, mapping.Domain);
                    conflicts.Add(conflict);
                    _conflicts.Add(conflict);
                    warnings.Add($"'{canonical}' is already an alternative of '{owner}'");
                }
            }

            foreach (var alt in mapping.Alternatives)
            {
                if (_byCanonical.TryGetValue(alt.Trim(), out var other) &&
                    !string.Equals(other.Canonical, canonical, StringComparison.OrdinalIgnoreCase))
                {
                    var conflict = new VocabularyConflict(canonical, alt, other.Domain, mapping.Domain);
                    conflicts.Add(conflict);
                    _conflicts.Add(conflict);
                    warnings.Add($"'{alt}' is already a canonical form for '{other.Canonical}'");
                }
            }

            if (conflicts.Count > 0)
                return new VocabularyLoadReport(0, 1, conflicts, warnings);
        }

        var clean = mapping with
        {
            Canonical = canonical,
            Alternatives = mapping.Alternatives
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        _byCanonical[canonical] = clean;
        Index(clean);
        return new VocabularyLoadReport(1, 0, Array.Empty<VocabularyConflict>(), warnings);
    }

    public VocabularyLoadReport AddRange(IEnumerable<SynonymMapping> mappings)
    {
        var added = 0;
        var skipped = 0;
        var conflicts = new List<VocabularyConflict>();
        var warnings = new List<string>();

        foreach (var m in mappings)
        {
            var report = Add(m);
            added += report.GroupsAdded;
            skipped += report.GroupsSkipped;
            conflicts.AddRange(report.Conflicts);
            warnings.AddRange(report.Warnings);
        }

        return new VocabularyLoadReport(added, skipped, conflicts, warnings);
    }

    public IReadOnlyList<string> Variants(string wordOrPhrase)
    {
        if (string.IsNullOrWhiteSpace(wordOrPhrase)) return Array.Empty<string>();
        var key = wordOrPhrase.Trim();

        if (_surfaceToCanonical.TryGetValue(key, out var canonicals))
        {
            var result = new List<string> { key };
            foreach (var c in canonicals)
            {
                if (!_byCanonical.TryGetValue(c, out var mapping)) continue;
                if (!mapping.Enabled) continue;

                result.Add(mapping.Canonical);

                // Forward expansion always applies; the reverse direction is
                // controlled by the index (bidirectional mappings only).
                result.AddRange(mapping.Alternatives);
            }

            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        return new[] { key };
    }

    public string? Canonical(string wordOrPhrase)
    {
        if (string.IsNullOrWhiteSpace(wordOrPhrase)) return null;
        return _surfaceToCanonical.TryGetValue(wordOrPhrase.Trim(), out var set) && set.Count > 0
            ? set.First()
            : null;
    }

    public bool AreSynonyms(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var va = Variants(a);
        return va.Contains(b, StringComparer.OrdinalIgnoreCase);
    }

    public bool Enable(string canonical, bool enabled)
    {
        if (!_byCanonical.TryGetValue(canonical, out var mapping)) return false;
        _byCanonical[canonical] = mapping with { Enabled = enabled };
        return true;
    }

    private void Index(SynonymMapping mapping)
    {
        // The canonical form always maps to itself.
        AddSurface(mapping.Canonical, mapping.Canonical);

        // Alternatives resolve back to the canonical only when the mapping is
        // bidirectional; a one-way mapping must not leak backwards.
        if (mapping.Direction != SynonymDirection.Bidirectional) return;

        foreach (var alternative in mapping.Alternatives)
            AddSurface(alternative, mapping.Canonical);
    }

    private void AddSurface(string surface, string canonical)
    {
        if (!_surfaceToCanonical.TryGetValue(surface, out var set))
        {
            set = new HashSet<string>(_options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            _surfaceToCanonical[surface] = set;
        }

        set.Add(canonical);
    }

    // --- serialization -----------------------------------------------------

    private sealed class Dto
    {
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        [JsonPropertyName("groups")] public List<GroupDto> Groups { get; set; } = new();
    }

    private sealed class GroupDto
    {
        [JsonPropertyName("canonical")] public string Canonical { get; set; } = "";
        [JsonPropertyName("alternatives")] public List<string> Alternatives { get; set; } = new();
        [JsonPropertyName("direction")] public string Direction { get; set; } = "bidirectional";
        [JsonPropertyName("domain")] public string Domain { get; set; } = "General";
        [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    }

    public string ExportJson()
    {
        var dto = new Dto
        {
            Groups = _byCanonical.Values.Select(m => new GroupDto
            {
                Canonical = m.Canonical,
                Alternatives = m.Alternatives.ToList(),
                Direction = m.Direction == SynonymDirection.Bidirectional ? "bidirectional" : "oneway",
                Domain = m.Domain.ToString(),
                Enabled = m.Enabled
            }).ToList()
        };

        return JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
    }

    public VocabularyLoadReport ImportJson(string json)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<Dto>(json);
            if (dto?.Groups is null)
                return new VocabularyLoadReport(0, 0, Array.Empty<VocabularyConflict>(), new[] { "no groups in document" });

            return AddRange(dto.Groups.Select(g => new SynonymMapping(
                g.Canonical,
                g.Alternatives,
                string.Equals(g.Direction, "oneway", StringComparison.OrdinalIgnoreCase)
                    ? SynonymDirection.OneWay
                    : SynonymDirection.Bidirectional,
                Enum.TryParse<VocabularyDomain>(g.Domain, true, out var d) ? d : VocabularyDomain.General,
                g.Enabled,
                "import")));
        }
        catch (JsonException ex)
        {
            return new VocabularyLoadReport(0, 0, Array.Empty<VocabularyConflict>(), new[] { $"invalid json: {ex.Message}" });
        }
    }
}
