using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;
using Xunit;

namespace CIE.Text.Tests;

public class TextTests
{
    private static readonly TextNormalizer Normalizer = new();
    private static readonly Tokenizer Tokenizer = new();

    [Fact]
    public void Normalizer_lowercases_and_folds_diacritics()
    {
        var result = Normalizer.Normalize("Café  NAÏVE\tRésumé");
        Assert.Equal("cafe naive resume", result.Text);
    }

    [Fact]
    public void Normalizer_preserves_original_input()
    {
        var result = Normalizer.Normalize("  Café  ");
        Assert.Equal("  Café  ", result.Original);
        Assert.Equal("cafe", result.Text);
    }

    [Fact]
    public void Normalizer_maps_back_to_original_offsets()
    {
        var result = Normalizer.Normalize("Open Notepad");
        // "notepad" starts at original index 5.
        Assert.Equal(5, result.ToOriginalIndex(result.Text.IndexOf("notepad", StringComparison.Ordinal)));
    }

    [Fact]
    public void Normalizer_collapses_whitespace_and_normalizes_quotes()
    {
        var result = Normalizer.Normalize("don’t   open   “Notepad”");
        Assert.Equal("don't open \"notepad\"", result.Text);
    }

    [Fact]
    public void Tokenizer_produces_offsets_into_the_original_input()
    {
        var normalized = Normalizer.Normalize("open notepad");
        var tokens = Tokenizer.Tokenize(normalized);

        Assert.Equal(2, tokens.Count);
        Assert.Equal("open", tokens[0].Text);
        Assert.Equal(0, tokens[0].OriginalStart);
        Assert.Equal(4, tokens[0].OriginalEnd);
        Assert.Equal(5, tokens[1].OriginalStart);
    }

    [Fact]
    public void Tokenizer_classifies_numbers_decimals_and_dates()
    {
        var normalized = Normalizer.Normalize("set volume to 50 and 3.5 on 2024-05-01");
        var tokens = Tokenizer.Tokenize(normalized);

        Assert.Contains(tokens, t => t.Category == TokenCategory.Number && t.Text == "50");
        Assert.Contains(tokens, t => t.Category == TokenCategory.Decimal && t.Text == "3.5");
        Assert.Contains(tokens, t => t.Category == TokenCategory.Date && t.Text == "2024-05-01");
    }

    [Fact]
    public void Tokenizer_splits_contractions()
    {
        var normalized = Normalizer.Normalize("don't open it");
        var tokens = Tokenizer.Tokenize(normalized);

        Assert.Contains(tokens, t => t.Text == "do" && t.Category == TokenCategory.Contraction);
        Assert.Contains(tokens, t => t.Text == "n't");
    }

    [Fact]
    public void Tokenizer_keeps_filenames_and_identifiers_whole()
    {
        var normalized = Normalizer.Normalize("open report.txt and app0");
        var tokens = Tokenizer.Tokenize(normalized);

        Assert.Contains(tokens, t => t.Text == "report.txt");
        Assert.Contains(tokens, t => t.Text == "app0");
    }

    [Fact]
    public void Stemmer_is_conservative_about_identifiers()
    {
        var stemmer = new PorterLiteStemmer();

        Assert.Equal("open", stemmer.Stem("opening"));
        Assert.Equal("report.txt", stemmer.Stem("report.txt"));
        Assert.Equal("app0", stemmer.Stem("app0"));
        Assert.Equal("this", stemmer.Stem("this"));
    }

    [Fact]
    public void Phrase_segmenter_splits_on_conjunctions()
    {
        var normalized = Normalizer.Normalize("open notepad and close calculator");
        var tokens = Tokenizer.Tokenize(normalized);
        var spans = new PhraseSegmenter().Segment(tokens);

        Assert.Equal(2, spans.Count);
        Assert.Equal("open notepad", spans[0].Text);
        Assert.Equal("close calculator", spans[1].Text);
    }

    [Fact]
    public void Ngrams_are_generated_from_words()
    {
        var normalized = Normalizer.Normalize("open the notepad");
        var tokens = Tokenizer.Tokenize(normalized);
        var grams = NGramGenerator.Generate(tokens, 1, 2);

        Assert.Contains("open", grams);
        Assert.Contains("open the", grams);
        Assert.Contains("the notepad", grams);
    }
}
