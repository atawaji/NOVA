using CIE.Contracts;
using CIE.Text;
using CIE.Text.Language;
using CIE.Text.Normalization;
using CIE.Text.Stemming;
using CIE.Text.Tokenization;

namespace CIE.Understanding.Negation;

public interface ILanguageAnalyzer
{
    LanguageSignals Analyze(string original, IReadOnlyList<Token> tokens);
}

/// <summary>
/// Rule-based understanding layer. No model, no network: a fixed set of
/// markers plus token order decides the utterance kind.
/// </summary>
public sealed class LanguageAnalyzer : ILanguageAnalyzer
{
    private static readonly StopWordProvider StopWords = new();

    private static readonly HashSet<string> Polite = new(StringComparer.OrdinalIgnoreCase)
    {
        "please", "kindly", "could", "would", "can", "may"
    };

    private static readonly HashSet<string> CommandVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "close", "launch", "start", "run", "stop", "kill", "search", "find",
        "locate", "create", "delete", "remove", "move", "copy", "rename", "send",
        "show", "list", "set", "turn", "shut", "restart", "install", "uninstall",
        "book", "order", "cancel", "refund", "remind", "schedule", "save", "print"
    };

    private static readonly HashSet<string> PastMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "yesterday", "earlier", "previously", "already", "ago", "before", "last", "had", "did", "was", "were"
    };

    public LanguageSignals Analyze(string original, IReadOnlyList<Token> tokens)
    {
        if (tokens.Count == 0) return LanguageSignals.Empty;

        var words = tokens.Where(t => t.IsWord).Select(t => t.Text).ToList();
        var markers = new List<string>();

        // --- negation ------------------------------------------------------
        var negationIndex = -1;
        for (var i = 0; i < words.Count; i++)
        {
            if (StopWordProvider.Negations.Contains(words[i], StringComparer.OrdinalIgnoreCase))
            {
                negationIndex = i;
                markers.Add(words[i]);
                break;
            }
        }

        var isNegated = negationIndex >= 0;

        // Negation scope: the words governed by the negator (up to the next clause).
        var scope = new List<string>();
        if (isNegated)
        {
            for (var i = negationIndex + 1; i < words.Count && scope.Count < 6; i++)
            {
                if (words[i] is "and" or "but" or "then") break;
                if (StopWords.IsStopWord(words[i])) continue;
                scope.Add(words[i]);
            }
        }

        // --- question ------------------------------------------------------
        var endsWithQuestionMark = original.TrimEnd().EndsWith('?');
        var startsWithQuestionWord = words.Count > 0 &&
            StopWordProvider.QuestionWords.Contains(words[0], StringComparer.OrdinalIgnoreCase);
        var hasInvertedAuxiliary = words.Count > 1 &&
            words[0] is "can" or "could" or "would" or "should" or "do" or "does" or "did" or "is" or "are" or "will";

        var isQuestion = endsWithQuestionMark || startsWithQuestionWord || hasInvertedAuxiliary;

        // --- tense / aspect -------------------------------------------------
        var isPastTense = words.Any(w => PastMarkers.Contains(w))
            || words.Any(w => w.EndsWith("ed", StringComparison.Ordinal) && w.Length > 4);

        // --- conditional ----------------------------------------------------
        var isConditional = words.Any(w => StopWordProvider.Conditionals.Contains(w, StringComparer.OrdinalIgnoreCase));

        // --- command --------------------------------------------------------
        var hasCommandVerb = words.Any(w => CommandVerbs.Contains(w));
        var hasPoliteMarker = words.Any(w => Polite.Contains(w));

        // A command is an imperative: a command verb, not a question, not negated,
        // and not a past-tense report of something that already happened.
        var isCommand = hasCommandVerb && !isQuestion && !isNegated && !isPastTense && !isConditional;

        var kind = isConditional ? UtteranceKind.Conditional
            : isQuestion ? UtteranceKind.Question
            : isPastTense && !isCommand ? UtteranceKind.Statement
            : isCommand ? UtteranceKind.Command
            : UtteranceKind.Unknown;

        return new LanguageSignals(
            isNegated,
            isQuestion,
            isCommand,
            isConditional,
            isPastTense,
            hasPoliteMarker,
            kind,
            scope,
            markers);
    }
}
