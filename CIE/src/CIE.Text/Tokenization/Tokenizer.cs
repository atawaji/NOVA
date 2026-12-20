using CIE.Text.Normalization;
using CIE.Text.Stemming;
using System.Text.RegularExpressions;

namespace CIE.Text.Tokenization;

public enum TokenCategory
{
    Word,
    Number,
    Decimal,
    Punctuation,
    Contraction,
    Date,
    Time,
    Symbol
}

/// <summary>
/// A token with both its normalized text and its position in the ORIGINAL input.
/// </summary>
public sealed record Token(
    string Text,
    string Raw,
    TokenCategory Category,
    int Start,
    int End,
    int OriginalStart,
    int OriginalEnd,
    int Index)
{
    public bool IsWord => Category is TokenCategory.Word or TokenCategory.Contraction;

    public bool IsNumber => Category is TokenCategory.Number or TokenCategory.Decimal;

    public override string ToString() => Text;
}

public interface ITokenizer
{
    IReadOnlyList<Token> Tokenize(NormalizedText text);
}

/// <summary>
/// Regex-driven tokenizer. Order of the alternation matters: multi-character
/// constructs (dates, times, decimals) must be tried before plain numbers.
/// </summary>
public sealed class Tokenizer : ITokenizer
{
    private static readonly Regex Pattern = new(
        @"(?<date>\b\d{4}-\d{1,2}-\d{1,2}\b|\b\d{1,2}/\d{1,2}/\d{2,4}\b)" +
        @"|(?<time>\b\d{1,2}:\d{2}(?::\d{2})?\s?(?:am|pm)?\b)" +
        @"|(?<decimal>\b\d+\.\d+\b)" +
        @"|(?<filename>\b[\w\-]+\.(?:txt|md|json|xml|csv|pdf|docx?|xlsx?|pptx?|png|jpe?g|gif|zip|exe|dll|cs|js|ts|py)\b)" +
        @"|(?<number>\b\d+\b)" +
        @"|(?<word>[^\W_]+(?:['’][^\W_]+)*)" +
        @"|(?<punct>[,.;:!?()\[\]{}""'\-—–/\\@#$%&*+=<>|~`^])" +
        @"|(?<symbol>\S)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IStemmer _stemmer;

    public Tokenizer(IStemmer? stemmer = null) => _stemmer = stemmer ?? new PorterLiteStemmer();

    public IReadOnlyList<Token> Tokenize(NormalizedText text)
    {
        var tokens = new List<Token>();
        if (text.IsEmpty) return tokens;

        var index = 0;
        foreach (Match m in Pattern.Matches(text.Text))
        {
            var category = m.Groups["date"].Success ? TokenCategory.Date
                : m.Groups["time"].Success ? TokenCategory.Time
                : m.Groups["decimal"].Success ? TokenCategory.Decimal
                : m.Groups["filename"].Success ? TokenCategory.Word
                : m.Groups["number"].Success ? TokenCategory.Number
                : m.Groups["word"].Success ? TokenCategory.Word
                : m.Groups["punct"].Success ? TokenCategory.Punctuation
                : TokenCategory.Symbol;

            var value = m.Value;

            // Split contractions into their parts, keeping original offsets.
            if (category == TokenCategory.Word && value.Contains('\''))
            {
                var cursor = m.Index;
                foreach (var part in SplitContraction(value))
                {
                    if (part.Length == 0) continue;
                    var partStart = cursor;
                    cursor += part.Length;
                    tokens.Add(new Token(
                        part,
                        text.OriginalSlice(partStart, cursor),
                        TokenCategory.Contraction,
                        partStart,
                        cursor,
                        text.ToOriginalIndex(partStart),
                        text.ToOriginalIndex(cursor - 1) + 1,
                        index++));
                }

                continue;
            }

            tokens.Add(new Token(
                value,
                text.OriginalSlice(m.Index, m.Index + m.Length),
                category,
                m.Index,
                m.Index + m.Length,
                text.ToOriginalIndex(m.Index),
                text.ToOriginalIndex(m.Index + m.Length - 1) + 1,
                index++));
        }

        return tokens;
    }

    /// <summary>Splits "don't" -> "do","n't" and "what's" -> "what","'s".</summary>
    private static IEnumerable<string> SplitContraction(string word)
    {
        var lower = word.ToLowerInvariant();
        foreach (var suffix in new[] { "n't", "'s", "'re", "'ve", "'ll", "'d", "'m" })
        {
            if (lower.EndsWith(suffix, StringComparison.Ordinal) && word.Length > suffix.Length)
            {
                yield return word[..^suffix.Length];
                yield return suffix;
                yield break;
            }
        }

        yield return word;
    }
}
