namespace AgenticAi.Web;

/// <summary>A piece of a source: a paragraph of text, or a table.</summary>
public abstract record SourceBlock;

public sealed record TextBlock(string Text) : SourceBlock;

public sealed record TableBlock(IReadOnlyList<string> Headings, IReadOnlyList<IReadOnlyList<string>> Rows) : SourceBlock;

/// <summary>
/// Splits a source into text and tables. The API writes rows as a Markdown table, which the model reads well but
/// people don't, so the page shows them as a table. Document passages can hold Markdown tables too, in which a "|"
/// inside a cell is written as "\|".
/// </summary>
public static class SourceText
{
    public static IReadOnlyList<SourceBlock> Parse(string text)
    {
        var blocks = new List<SourceBlock>();
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var paragraph = new List<string>();
        var index = 0;
        while (index < lines.Length)
        {
            if (IsTableLine(lines[index]) && index + 1 < lines.Length && IsSeparator(lines[index + 1]))
            {
                AddParagraph(blocks, paragraph);
                var headings = Cells(lines[index]);
                var rows = new List<IReadOnlyList<string>>();
                index += 2;
                while (index < lines.Length && IsTableLine(lines[index]))
                {
                    rows.Add(Cells(lines[index]));
                    index++;
                }

                blocks.Add(new TableBlock(headings, rows));
                continue;
            }

            paragraph.Add(lines[index]);
            index++;
        }

        AddParagraph(blocks, paragraph);
        return blocks;
    }

    /// <summary>
    /// The rows a quote is made of, when every line of it is a table row, such as "| Closed | 54 |". Separator lines are
    /// left out. Empty when the quote is ordinary text, which the page then shows as it is.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> QuoteRows(string? quote)
    {
        var lines = (quote ?? "").ReplaceLineEndings("\n").Split('\n').Where(line => line.Trim().Length > 0).ToList();
        if (lines.Count == 0 || !lines.All(IsTableLine))
        {
            return [];
        }

        return [.. lines.Where(line => !IsSeparator(line)).Select(line => (IReadOnlyList<string>)Cells(line))];
    }

    /// <summary>
    /// Whether a table row is one the quote is made of: the quote's cells, in order, are the row's or a run of them.
    /// Case and runs of spaces are ignored, as the quote check ignores them.
    /// </summary>
    public static bool IsQuoted(IReadOnlyList<string> row, IReadOnlyList<IReadOnlyList<string>> quoteRows) =>
        quoteRows.Any(quoted => quoted.Count > 0 && quoted.Count <= row.Count && Enumerable.Range(0, row.Count - quoted.Count + 1)
            .Any(start => quoted.Select((cell, offset) => Same(cell, row[start + offset])).All(same => same)));

    /// <summary>
    /// How many rows of the source's tables the quote picks out, or 0 unless every line of the quote is a row or a table's
    /// headings. The page then shows the quote as it is, so that no part of it is lost, such as a line cut off in a cell.
    /// </summary>
    public static int CountQuotedRows(string text, string? quote)
    {
        var quoteRows = QuoteRows(quote);
        var tables = Parse(text).OfType<TableBlock>().ToList();
        var everyLineShown = quoteRows.All(quoted =>
            tables.Any(table => IsQuoted(table.Headings, [quoted]) || table.Rows.Any(row => IsQuoted(row, [quoted]))));
        return quoteRows.Count == 0 || !everyLineShown
            ? 0
            : tables.Sum(table => table.Rows.Count(row => IsQuoted(row, quoteRows)));
    }

    private static bool Same(string a, string b) =>
        string.Equals(string.Join(' ', a.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), string.Join(' ', b.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparison.OrdinalIgnoreCase);

    private static void AddParagraph(List<SourceBlock> blocks, List<string> paragraph)
    {
        var text = string.Join('\n', paragraph).Trim();
        if (text.Length > 0)
        {
            blocks.Add(new TextBlock(text));
        }

        paragraph.Clear();
    }

    // A row has at least one unescaped "|". Documents can leave out the bars at each end, as Markdown allows.
    private static bool IsTableLine(string line) => line.Trim().Length > 0 && Split(line).Count > 1;

    private static bool IsSeparator(string line) =>
        IsTableLine(line) && Split(line).All(cell => cell.Trim().Trim(':') is { Length: > 0 } dashes && dashes.All(c => c == '-'));

    private static string[] Cells(string line) => [.. Split(line).Select(cell => cell.Trim().Replace(@"\|", "|", StringComparison.Ordinal))];

    // Splits on the bars that aren't escaped as "\|", after removing one bar at each end, so that an empty first or
    // last cell is kept.
    private static List<string> Split(string line)
    {
        var text = line.Trim();
        if (text.StartsWith('|'))
        {
            text = text[1..];
        }

        if (text.EndsWith('|') && !text.EndsWith(@"\|", StringComparison.Ordinal))
        {
            text = text[..^1];
        }

        var cells = new List<string>();
        var cell = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\\' && index + 1 < text.Length && text[index + 1] == '|')
            {
                index++;
            }
            else if (text[index] == '|')
            {
                cells.Add(text[cell..index]);
                cell = index + 1;
            }
        }

        cells.Add(text[cell..]);
        return cells;
    }
}
