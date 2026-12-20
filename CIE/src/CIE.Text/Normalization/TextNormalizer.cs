using System.Text;

namespace CIE.Text.Normalization;

/// <summary>
/// Normalized text plus a character map back into the original input. Original
/// input is never discarded: entity offsets and explanations must point at the
/// text the user actually typed.
/// </summary>
public sealed class NormalizedText
{
    private readonly int[] _offsetMap;

    public NormalizedText(string original, string text, int[] offsetMap)
    {
        Original = original;
        Text = text;
        _offsetMap = offsetMap;
    }

    public string Original { get; }

    public string Text { get; }

    public bool IsEmpty => Text.Length == 0;

    /// <summary>Maps an index in <see cref="Text"/> back to the original input.</summary>
    public int ToOriginalIndex(int normalizedIndex)
    {
        if (_offsetMap.Length == 0) return 0;
        if (normalizedIndex <= 0) return _offsetMap[0];
        if (normalizedIndex >= _offsetMap.Length) return _offsetMap[^1];
        return _offsetMap[normalizedIndex];
    }

    /// <summary>Extracts the original substring covering a normalized range.</summary>
    public string OriginalSlice(int normalizedStart, int normalizedEnd)
    {
        if (Original.Length == 0 || normalizedEnd <= normalizedStart) return string.Empty;
        var start = ToOriginalIndex(normalizedStart);
        var end = ToOriginalIndex(Math.Max(normalizedStart, normalizedEnd - 1)) + 1;
        end = Math.Clamp(end, start, Original.Length);
        return Original.Substring(start, end - start);
    }

    public override string ToString() => Text;
}

public sealed class TextNormalizationOptions
{
    public bool Lowercase { get; init; } = true;

    public bool FoldDiacritics { get; init; } = true;

    public bool CollapseWhitespace { get; init; } = true;

    public bool NormalizePunctuation { get; init; } = true;

    /// <summary>Keeps letters/digits/space and a small punctuation set; drops the rest.</summary>
    public bool StripControlCharacters { get; init; } = true;

    public static TextNormalizationOptions Default { get; } = new();
}

public interface ITextNormalizer
{
    NormalizedText Normalize(string input);
}

/// <summary>
/// Deterministic, culture-independent normalizer. Every transformation records
/// the source index of the character it produced.
/// </summary>
public sealed class TextNormalizer : ITextNormalizer
{
    private readonly TextNormalizationOptions _options;

    public TextNormalizer(TextNormalizationOptions? options = null) => _options = options ?? TextNormalizationOptions.Default;

    public NormalizedText Normalize(string input)
    {
        input ??= string.Empty;
        var text = new StringBuilder(input.Length);
        var map = new List<int>(input.Length);
        var lastWasSpace = false;

        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];

            if (_options.StripControlCharacters && char.IsControl(c) && c is not '\t' and not '\n' and not '\r')
                continue;

            if (char.IsWhiteSpace(c))
            {
                if (_options.CollapseWhitespace && lastWasSpace) continue;
                text.Append(' ');
                map.Add(i);
                lastWasSpace = true;
                continue;
            }

            lastWasSpace = false;

            if (_options.NormalizePunctuation)
                c = NormalizePunctuationChar(c);

            var value = _options.Lowercase ? c.ToString().ToLowerInvariant() : c.ToString();
            var folded = _options.FoldDiacritics ? Fold(value[0]) : value;
            if (_options.Lowercase) folded = folded.ToLowerInvariant();
            foreach (var ch in folded)
            {
                text.Append(ch);
                map.Add(i);
            }
        }

        // Trim leading/trailing spaces while keeping the map aligned.
        var start = 0;
        var end = text.Length;
        while (start < end && text[start] == ' ') start++;
        while (end > start && text[end - 1] == ' ') end--;

        var slice = text.ToString(start, end - start);
        var sliceMap = map.Skip(start).Take(end - start).ToArray();
        return new NormalizedText(input, slice, sliceMap);
    }

    private static char NormalizePunctuationChar(char c) => c switch
    {
        '\u2018' or '\u2019' or '\u201B' or '\u2032' => '\'',
        '\u201C' or '\u201D' or '\u201F' or '\u2033' => '"',
        '\u2013' or '\u2014' or '\u2212' => '-',
        '\u2026' => '.',
        '\u00A0' => ' ',
        _ => c
    };

    private static string Fold(char c)
    {
        if (c < 128) return c.ToString();

        return c switch
        {
            'à' or 'á' or 'â' or 'ã' or 'ä' or 'å' or 'ā' or 'ă' or 'ą' => "a",
            'ç' or 'ć' or 'č' => "c",
            'è' or 'é' or 'ê' or 'ë' or 'ē' or 'ė' or 'ę' => "e",
            'ì' or 'í' or 'î' or 'ï' or 'ī' or 'į' => "i",
            'ñ' or 'ń' => "n",
            'ò' or 'ó' or 'ô' or 'õ' or 'ö' or 'ø' or 'ō' => "o",
            'ù' or 'ú' or 'û' or 'ü' or 'ū' or 'ų' => "u",
            'ý' or 'ÿ' => "y",
            'š' or 'ś' => "s",
            'ž' or 'ź' or 'ż' => "z",
            'ł' => "l",
            'ř' => "r",
            'ť' => "t",
            'ď' => "d",
            'ň' => "n",
            _ => c.ToString()
        };
    }
}
