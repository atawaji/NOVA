using CIE.Contracts;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using CIE.Vocabulary.Synonyms;

namespace CIE.Intents.Matching;

public sealed record PatternMatchResult(
    IntentPattern Pattern,
    double Score,
    IReadOnlyDictionary<string, string> Slots,
    IReadOnlyList<string> MatchedPhrases,
    int Specificity);

public interface IPatternMatcher
{
    PatternMatchResult? Match(
        IntentPattern pattern,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        IReadOnlySet<string>? ignoredWords = null);
}

/// <summary>
/// Contiguous pattern matching with two deliberate allowances:
/// filler tokens (stop words / ignored words) may be skipped BETWEEN parts,
/// and a part may match any synonym of its word. A pattern's own literal stop
/// word ("flight <b>to</b> X") is tried before filler is skipped.
/// </summary>
public sealed class PatternMatcher : IPatternMatcher
{
    private readonly ISynonymDictionary _synonyms;
    private readonly IStopWordProvider _stopWords;

    public PatternMatcher(ISynonymDictionary synonyms, IStopWordProvider? stopWords = null)
    {
        _synonyms = synonyms;
        _stopWords = stopWords ?? new StopWordProvider();
    }

    public PatternMatchResult? Match(
        IntentPattern pattern,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        IReadOnlySet<string>? ignoredWords = null)
    {
        if (pattern.Parts.Count == 0 || tokens.Count == 0) return null;

        var slots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var phrases = new List<string>();

        var consumed = TryMatch(pattern, tokens, entities, 0, 0, slots, phrases, 0, ignoredWords, out var specificity);
        if (consumed is null) return null;

        // Guard runs against the reconstructed phrase.
        var phrase = string.Join(' ', phrases);
        if (pattern.Guard is not null && !pattern.Guard(phrase)) return null;

        return new PatternMatchResult(pattern, consumed.Value, slots, phrases, specificity);
    }

    private double? TryMatch(
        IntentPattern pattern,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        int partIndex,
        int tokenIndex,
        Dictionary<string, string> slots,
        List<string> phrases,
        double accumulated,
        IReadOnlySet<string>? ignoredWords,
        out int specificity)
    {
        specificity = 0;

        if (partIndex >= pattern.Parts.Count)
        {
            if (tokenIndex == 0) return null;
            specificity = pattern.Parts.Count(p => p.Kind is not PatternPartKind.Optional);
            return accumulated;
        }

        var part = pattern.Parts[partIndex];

        // 1. Try to consume the current token directly (literal match wins).
        var direct = TryConsume(part, tokens, entities, tokenIndex, slots, phrases);
        if (direct is not null)
        {
            var next = TryMatch(pattern, tokens, entities, partIndex + 1, direct.Value.NextIndex,
                slots, phrases, accumulated + direct.Value.Weight, ignoredWords, out specificity);
            if (next is not null) return next;
            Rollback(slots, phrases, direct.Value);
        }

        // 2. Optional parts may be skipped entirely.
        if (part.Kind == PatternPartKind.Optional)
        {
            var skipped = TryMatch(pattern, tokens, entities, partIndex + 1, tokenIndex,
                slots, phrases, accumulated, ignoredWords, out specificity);
            if (skipped is not null) return skipped;
        }

        // 3. Skip filler tokens between parts.
        if (pattern.AllowFillerBetweenParts && tokenIndex < tokens.Count && IsFiller(tokens[tokenIndex], ignoredWords))
        {
            var skipped = TryMatch(pattern, tokens, entities, partIndex, tokenIndex + 1,
                slots, phrases, accumulated, ignoredWords, out specificity);
            if (skipped is not null) return skipped;
        }

        return null;
    }

    private (int NextIndex, double Weight, string? SlotName)? TryConsume(
        PatternPart part,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<EntityMatch> entities,
        int tokenIndex,
        Dictionary<string, string> slots,
        List<string> phrases)
    {
        if (tokenIndex >= tokens.Count) return null;
        var token = tokens[tokenIndex];

        switch (part.Kind)
        {
            case PatternPartKind.Word:
            case PatternPartKind.Alternative:
            {
                if (!token.IsWord) return null;
                if (!MatchesAny(token.Text, part.Alternatives)) return null;
                phrases.Add(token.Text);
                return (tokenIndex + 1, part.Weight, null);
            }

            case PatternPartKind.Optional:
            {
                if (!token.IsWord) return null;
                if (!MatchesAny(token.Text, part.Alternatives)) return null;
                phrases.Add(token.Text);
                return (tokenIndex + 1, 0.0, null);
            }

            case PatternPartKind.AnyWord:
            {
                if (!token.IsWord) return null;
                phrases.Add(token.Text);
                return (tokenIndex + 1, part.Weight, null);
            }

            case PatternPartKind.Slot:
            {
                // Skip filler so "book flight to Paris" captures "paris".
                var index = tokenIndex;
                while (index < tokens.Count && IsFiller(tokens[index], null)) index++;
                if (index >= tokens.Count) return null;

                var target = tokens[index];
                if (!target.IsWord && !target.IsNumber) return null;

                var value = target.Text;
                if (part.SlotName is not null) slots[part.SlotName] = value;
                phrases.Add(value);
                return (index + 1, part.Weight, part.SlotName);
            }

            case PatternPartKind.Entity:
            {
                var entity = entities.FirstOrDefault(e =>
                    string.Equals(e.Type, part.Alternatives[0], StringComparison.OrdinalIgnoreCase) &&
                    e.TokenStart == tokenIndex);
                if (entity is null) return null;

                var value = entity.Value ?? entity.Raw;
                if (part.SlotName is not null) slots[part.SlotName] = value;
                phrases.Add(value);
                return (tokenIndex + Math.Max(1, entity.TokenCount), part.Weight, part.SlotName);
            }

            default:
                return null;
        }
    }

    private void Rollback(Dictionary<string, string> slots, List<string> phrases, (int NextIndex, double Weight, string? SlotName) consumed)
    {
        if (consumed.SlotName is not null) slots.Remove(consumed.SlotName);
        if (phrases.Count > 0) phrases.RemoveAt(phrases.Count - 1);
    }

    /// <summary>A word matches when it equals an alternative or is a synonym of one.</summary>
    private bool MatchesAny(string token, IReadOnlyList<string> alternatives)
    {
        foreach (var alternative in alternatives)
        {
            if (string.Equals(token, alternative, StringComparison.OrdinalIgnoreCase)) return true;

            var variants = _synonyms.Variants(alternative);
            if (variants.Contains(token, StringComparer.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private bool IsFiller(Token token, IReadOnlySet<string>? ignoredWords)
    {
        if (!token.IsWord) return true;
        if (_stopWords.IsStopWord(token.Text)) return true;
        return ignoredWords is not null && ignoredWords.Contains(token.Text);
    }
}
