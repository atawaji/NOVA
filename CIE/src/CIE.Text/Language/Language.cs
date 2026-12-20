using CIE.Text.Normalization;
using CIE.Text.Tokenization;
using System.Text;

namespace CIE.Text.Language;

public interface IStopWordProvider
{
    bool IsStopWord(string word);

    IReadOnlySet<string> Words { get; }
}

/// <summary>English stop words, split by role so understanding can use them.</summary>
public sealed class StopWordProvider : IStopWordProvider
{
    private readonly HashSet<string> _words;

    public StopWordProvider(IEnumerable<string>? extra = null)
    {
        _words = new HashSet<string>(Core, StringComparer.OrdinalIgnoreCase);
        if (extra is not null)
            foreach (var w in extra) _words.Add(w);
    }

    public bool IsStopWord(string word) => _words.Contains(word);

    public IReadOnlySet<string> Words => _words;

    public static IReadOnlyList<string> Core { get; } = new[]
    {
        "a", "an", "the", "and", "or", "but", "if", "then", "so", "because",
        "of", "to", "in", "on", "at", "by", "for", "with", "about", "from", "into", "over", "under",
        "is", "are", "was", "were", "be", "been", "being", "am",
        "do", "does", "did", "have", "has", "had",
        "i", "me", "my", "we", "our", "you", "your", "he", "she", "it", "they", "them", "their",
        "this", "that", "these", "those", "there", "here",
        "please", "just", "really", "very", "some", "any", "all", "would", "could", "should", "can", "will", "shall",
        "what", "why", "how", "when", "where", "who", "which", "whose", "whom",
        // Negations are filler for MATCHING: they are interpreted separately by
        // the language analyzer, so a pattern must be able to see past them.
        "not", "no", "never", "cannot", "n't"
    };

    public static IReadOnlyList<string> Negations { get; } = new[] { "not", "no", "never", "none", "nobody", "nothing", "neither", "nor", "cannot", "n't", "without" };

    public static IReadOnlyList<string> QuestionWords { get; } = new[] { "what", "why", "how", "when", "where", "who", "which", "whose", "whom" };

    public static IReadOnlyList<string> Conditionals { get; } = new[] { "if", "unless", "when", "whenever", "provided", "assuming" };

    public static IReadOnlyList<string> PastTenseMarkers { get; } = new[] { "yesterday", "earlier", "previously", "already", "ago", "before" };
}

public sealed record PhraseSpan(string Text, int StartToken, int EndToken)
{
    public int TokenCount => EndToken - StartToken + 1;

    public override string ToString() => Text;
}

public interface IPhraseSegmenter
{
    /// <summary>Splits tokens into phrases at clause boundaries (punctuation, conjunctions).</summary>
    IReadOnlyList<PhraseSpan> Segment(IReadOnlyList<Token> tokens);
}

public sealed class PhraseSegmenter : IPhraseSegmenter
{
    private static readonly HashSet<string> Breakers = new(StringComparer.OrdinalIgnoreCase)
    {
        ",", ";", ":", "!", "?", "and", "then", "but", "also", "after", "before"
    };

    public IReadOnlyList<PhraseSpan> Segment(IReadOnlyList<Token> tokens)
    {
        var spans = new List<PhraseSpan>();
        var start = -1;

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var isBreaker = token.Category == TokenCategory.Punctuation || Breakers.Contains(token.Text);

            if (isBreaker)
            {
                if (start >= 0) spans.Add(Build(tokens, start, i - 1));
                start = -1;
                continue;
            }

            if (start < 0) start = i;
        }

        if (start >= 0) spans.Add(Build(tokens, start, tokens.Count - 1));
        return spans;
    }

    private static PhraseSpan Build(IReadOnlyList<Token> tokens, int start, int end)
    {
        var sb = new StringBuilder();
        for (var i = start; i <= end; i++)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(tokens[i].Text);
        }

        return new PhraseSpan(sb.ToString(), start, end);
    }
}

public static class NGramGenerator
{
    public static IReadOnlyList<string> Generate(IReadOnlyList<Token> tokens, int minSize = 1, int maxSize = 3)
    {
        var result = new List<string>();
        if (tokens.Count == 0) return result;

        var words = tokens.Where(t => t.IsWord || t.IsNumber).Select(t => t.Text).ToArray();
        for (var size = minSize; size <= maxSize; size++)
        {
            for (var i = 0; i + size <= words.Length; i++)
            {
                result.Add(string.Join(' ', words.Skip(i).Take(size)));
            }
        }

        return result;
    }
}

/// <summary>Pluggable language identification; English-only for the first release.</summary>
public interface ILanguageIdentifier
{
    string Identify(NormalizedText text);
}

public sealed class EnglishLanguageIdentifier : ILanguageIdentifier
{
    public string Identify(NormalizedText text) => "en";
}
