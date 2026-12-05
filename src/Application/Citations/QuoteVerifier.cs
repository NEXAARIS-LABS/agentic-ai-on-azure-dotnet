using System.Text.RegularExpressions;

namespace AgenticAi.Application.Citations;

/// <summary>Checks quotes against the sources without a model.</summary>
internal static partial class QuoteVerifier
{
    // A shorter quote, such as "18", could come from almost anywhere.
    private const int MinimumWords = 3;

    private const string Word = @"[\p{L}\p{N}£$€%]";
    private const string NotWords = @"[^\p{L}\p{N}£$€%]+";

    /// <summary>Splits a reply into statements, keeping every character.</summary>
    public static IReadOnlyList<string> Split(string reply) => StatementBreak().Split(reply);

    /// <summary>Finds the best-ranked source that holds the quote and every figure in the statement.</summary>
    public static Citation? FindSource(string statement, string quote, IReadOnlyList<Citation> sources)
    {
        var lines = Lines(quote);
        var isLongEnough = lines.Sum(line => line.Split(' ').Length) >= MinimumWords;
        return lines.Count == 0
            ? null
            : sources.FirstOrDefault(source =>
                (isLongEnough || IsWholeRows(lines, source.Text))
                && FindHeaders(lines, source.Text) is { } headers
                // From the source, because the model can write £1.50 as £1,50.
                && Figures(statement).IsSubsetOf(Figures($"{CopyFrom(source.Text, quote)}\n{headers}")));
    }

    // A short row such as "| Closed | 54 |" means something with its header, but only if it is the whole row.
    private static bool IsWholeRows(IReadOnlyList<string> lines, string text)
    {
        var rows = text.Split('\n').Where(row => row.StartsWith('|')).Select(Normalise).ToHashSet();
        return lines.All(rows.Contains);
    }

    /// <summary>Copies the quoted text from the source, because the model can change its case or add characters.</summary>
    public static string CopyFrom(string source, string quote) =>
        string.Join('\n', Lines(quote).Select(line => Regex.Match(
            source,
            $"(?<!{Word}){string.Join(NotWords, line.Split(' ').Select(Regex.Escape))}(?!{Word})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Value));

    // Returns null if the quote isn't in the text. Its lines can be apart, such as the header and one row of a table.
    private static string? FindHeaders(IReadOnlyList<string> lines, string text)
    {
        var normalised = $" {Normalise(text)} ";
        if (!lines.All(line => normalised.Contains($" {line} ", StringComparison.Ordinal)))
        {
            return null;
        }

        // A value in a table row only makes sense with the header above it.
        var headers = new List<string>();
        var header = "";
        var isInTable = false;
        foreach (var row in text.Split('\n'))
        {
            var isRow = row.StartsWith('|');
            header = isRow && !isInTable ? row : header;
            isInTable = isRow;
            if (isRow && lines.Any(line => $" {Normalise(row)} ".Contains($" {line} ", StringComparison.Ordinal)))
            {
                headers.Add(header);
            }
        }

        return string.Join('\n', headers);
    }

    private static HashSet<string> Figures(string text) =>
        [.. Figure().Matches(text).Select(match => match.Value.Replace(",", "", StringComparison.Ordinal))];

    private static List<string> Lines(string quote) =>
        [.. quote.Split('\n').Select(Normalise).Where(line => line.Length > 0)];

    private static string Normalise(string text) => NotWord().Replace(text.ToLowerInvariant(), " ").Trim();

    // After the end of a sentence, or a line.
    [GeneratedRegex(@"(?<=[.!?]\s+)(?=[A-Z])|(?<=\n)(?=\S)")]
    private static partial Regex StatementBreak();

    [GeneratedRegex(NotWords)]
    private static partial Regex NotWord();

    [GeneratedRegex(@"\d+(?:[.,]\d+)*")]
    private static partial Regex Figure();
}
