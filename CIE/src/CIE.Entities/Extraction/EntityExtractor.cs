using CIE.Contracts;
using System.Text.RegularExpressions;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;

namespace CIE.Entities.Extraction;

public interface IEntityExtractor
{
    IReadOnlyList<EntityMatch> Extract(NormalizedText text, IReadOnlyList<Token> tokens);

    IReadOnlyList<EntityTypeDefinition> Types { get; }
}

/// <summary>
/// Runs every registered entity type over the normalized text, then resolves
/// overlaps by (priority, length, earliest start) so "50%" never also yields
/// a bare "50" number.
/// </summary>
public sealed class EntityExtractor : IEntityExtractor
{
    private readonly List<EntityTypeDefinition> _types;

    public EntityExtractor(IEnumerable<EntityTypeDefinition>? types = null)
    {
        _types = types?.ToList() ?? BuiltInEntities.All.ToList();
    }

    public IReadOnlyList<EntityTypeDefinition> Types => _types;

    public void Register(EntityTypeDefinition definition)
    {
        if (_types.All(t => !string.Equals(t.Name, definition.Name, StringComparison.OrdinalIgnoreCase)))
            _types.Add(definition);
    }

    public IReadOnlyList<EntityMatch> Extract(NormalizedText text, IReadOnlyList<Token> tokens)
    {
        if (text.IsEmpty) return Array.Empty<EntityMatch>();

        var candidates = new List<EntityMatch>();

        foreach (var type in _types)
        {
            foreach (Match m in type.Pattern.Matches(text.Text))
            {
                if (m.Length == 0) continue;

                var raw = text.OriginalSlice(m.Index, m.Index + m.Length);
                var validation = type.Validator(m.Value);

                var start = text.ToOriginalIndex(m.Index);
                var end = text.ToOriginalIndex(m.Index + m.Length - 1) + 1;

                candidates.Add(new EntityMatch(
                    type.Name,
                    raw,
                    validation.Normalized ?? m.Value,
                    start,
                    end,
                    validation.IsValid ? 0.9 : 0.3,
                    validation.IsValid,
                    validation.Error,
                    validation.Resolved));
            }
        }

        var resolved = ResolveOverlaps(candidates);
        return AttachTokenSpans(resolved, tokens);
    }

    private List<EntityMatch> ResolveOverlaps(List<EntityMatch> candidates)
    {
        var ordered = candidates
            .OrderByDescending(c => PriorityOf(c.Type))
            .ThenByDescending(c => c.Length)
            .ThenBy(c => c.Start)
            .ToList();

        var accepted = new List<EntityMatch>();
        foreach (var candidate in ordered)
        {
            var overlaps = accepted.Any(a => candidate.Start < a.End && a.Start < candidate.End);
            if (!overlaps) accepted.Add(candidate);
        }

        return accepted.OrderBy(c => c.Start).ToList();
    }

    private int PriorityOf(string typeName) =>
        _types.FirstOrDefault(t => string.Equals(t.Name, typeName, StringComparison.OrdinalIgnoreCase))?.Priority ?? 0;

    private static List<EntityMatch> AttachTokenSpans(List<EntityMatch> entities, IReadOnlyList<Token> tokens)
    {
        if (tokens.Count == 0) return entities;

        var result = new List<EntityMatch>(entities.Count);
        foreach (var entity in entities)
        {
            var first = -1;
            var count = 0;
            for (var i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if (t.OriginalStart >= entity.Start && t.OriginalEnd <= entity.End)
                {
                    if (first < 0) first = i;
                    count++;
                }
            }

            result.Add(entity with { TokenStart = first, TokenCount = Math.Max(1, count) });
        }

        return result;
    }
}
