using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;

BenchmarkRunner.Run<EngineBenchmarks>();

public class EngineBenchmarks
{
    private TextNormalizer _normalizer = null!;
    private Tokenizer _tokenizer = null!;
    private readonly string _input = "Please set the volume to 75 percent and open report.txt";

    [GlobalSetup]
    public void Setup()
    {
        _normalizer = new TextNormalizer();
        _tokenizer = new Tokenizer(new PorterLiteStemmer());
    }

    [Benchmark]
    public NormalizedText Normalize() => _normalizer.Normalize(_input);

    [Benchmark]
    public IReadOnlyList<Token> Tokenize()
    {
        var normalized = _normalizer.Normalize(_input);
        return _tokenizer.Tokenize(normalized);
    }
}
