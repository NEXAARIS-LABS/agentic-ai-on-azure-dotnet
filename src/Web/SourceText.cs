namespace AgenticAi.Web;

/// <summary>A piece of a source: a paragraph of text, or a table of rows from a data tool.</summary>
public abstract record SourceBlock;

public sealed record TextBlock(string Text) : SourceBlock;

public sealed record TableBlock(IReadOnlyList<string> Headings, IReadOnlyList<IReadOnlyList<string>> Rows) : SourceBlock;

/// <summary>
/// Splits a source into text and tables. The API writes rows as a Markdown table, which the model reads well but
/// people don't, so the page shows them as a table. Values never contain "|", because the API replaces it.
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

    private static bool IsTableLine(string line) => line.TrimStart().StartsWith('|');

    private static bool IsSeparator(string line) =>
        IsTableLine(line) && line.Trim().Trim('|').Split('|').All(cell => cell.Trim() is { Length: > 0 } dashes && dashes.All(c => c is '-' or ':'));

    private static string[] Cells(string line) => [.. line.Trim().Trim('|').Split('|').Select(cell => cell.Trim())];
}
