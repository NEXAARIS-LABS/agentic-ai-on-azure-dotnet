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
