namespace CIE.Contracts;

public enum UtteranceKind
{
    Command,
    Question,
    Statement,
    Conditional,
    Unknown
}

/// <summary>
/// Deterministic language signals. These are what let the engine distinguish
/// "open Notepad" from "do not open Notepad", "why is Notepad open?" and
/// "I opened Notepad yesterday" — the same vocabulary, different intent.
/// </summary>
public sealed record LanguageSignals(
    bool IsNegated,
    bool IsQuestion,
    bool IsCommand,
    bool IsConditional,
    bool IsPastTense,
    bool HasPoliteMarker,
    UtteranceKind Kind,
    IReadOnlyList<string> NegationScope,
    IReadOnlyList<string> Markers)
{
    public static LanguageSignals Empty { get; } = new(
        false, false, false, false, false, false, UtteranceKind.Unknown,
        Array.Empty<string>(), Array.Empty<string>());

    public override string ToString() =>
        $"{Kind}{(IsNegated ? " negated" : "")}{(IsPastTense ? " past" : "")}";
}
