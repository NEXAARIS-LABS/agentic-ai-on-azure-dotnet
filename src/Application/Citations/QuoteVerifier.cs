using System.Text.RegularExpressions;

namespace AgenticAi.Application.Citations;

/// <summary>Checks quotes against the sources without a model.</summary>
internal static partial class QuoteVerifier
{
    // A shorter quote, such as "18", could come from almost anywhere.
    private const int MinimumWords = 3;

    /// <summary>Splits a reply into statements, keeping every character.</summary>
    public static IReadOnlyList<string> Split(string reply) => StatementBreak().Split(reply);

    /// <summary>Finds the best-ranked source that holds the quote and every figure in the statement.</summary>
    public static Citation? FindSource(string statement, string quote, IReadOnlyList<Citation> sources)
    {
        var lines = quote.Split('\n').Select(Normalise).Where(line => line.Length > 0).ToList();
        return lines.Sum(line => line.Split(' ').Length) < MinimumWords
            ? null
            : sources.FirstOrDefault(source =>
                FindHeaders(lines, source.Text) is { } headers
                && Figures(statement).IsSubsetOf(Figures($"{quote}\n{headers}")));
    }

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

    private static string Normalise(string text) => NotWord().Replace(text.ToLowerInvariant(), " ").Trim();

    // After the end of a sentence, or a line.
    [GeneratedRegex(@"(?<=[.!?]\s+)(?=[A-Z])|(?<=\n)(?=\S)")]
    private static partial Regex StatementBreak();

    [GeneratedRegex(@"[^\p{L}\p{N}£$€%]+")]
    private static partial Regex NotWord();

    [GeneratedRegex(@"\d+(?:[.,]\d+)*")]
    private static partial Regex Figure();
}
