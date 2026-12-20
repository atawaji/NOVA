namespace CIE.Text.Stemming;

public interface IStemmer
{
    /// <summary>
    /// Stems a single lowercase word. Returns the input unchanged when stemming
    /// would be unsafe (short words, digits, identifiers, proper-name-like input).
    /// </summary>
    string Stem(string word);
}

/// <summary>
/// Lightweight, deterministic suffix stemmer. Deliberately conservative: it
/// never stems tokens containing digits, dots, slashes or underscores, so
/// product names and identifiers survive intact.
/// </summary>
public sealed class PorterLiteStemmer : IStemmer
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "this", "thus", "yes", "was", "has", "his", "its", "is", "us", "as", "at", "in", "on", "of", "or"
    };

    public string Stem(string word)
    {
        if (string.IsNullOrEmpty(word) || word.Length < 4) return word;
        if (Protected.Contains(word)) return word;
        if (word.Any(c => char.IsDigit(c) || c is '.' or '/' or '\\' or '_' or '@' or ':')) return word;

        var w = word;

        if (w.EndsWith("ies", StringComparison.Ordinal) && w.Length > 4)
            return w[..^3] + "y";

        if (w.EndsWith("sses", StringComparison.Ordinal))
            return w[..^2];

        if (w.EndsWith("ing", StringComparison.Ordinal) && w.Length > 5)
            return TrimDouble(w[..^3]);

        if (w.EndsWith("edly", StringComparison.Ordinal) && w.Length > 6)
            return w[..^4];

        if (w.EndsWith("ed", StringComparison.Ordinal) && w.Length > 4)
            return TrimDouble(w[..^2]);

        if (w.EndsWith("es", StringComparison.Ordinal) && w.Length > 4)
            return w[..^2];

        if (w.EndsWith("s", StringComparison.Ordinal) && w.Length > 3
            && !w.EndsWith("ss", StringComparison.Ordinal)
            && !w.EndsWith("us", StringComparison.Ordinal)
            && !w.EndsWith("is", StringComparison.Ordinal))
            return w[..^1];

        return w;
    }

    private static string TrimDouble(string w) =>
        w.Length >= 2 && w[^1] == w[^2] && !"aeiou".Contains(w[^1]) ? w[..^1] : w;
}
