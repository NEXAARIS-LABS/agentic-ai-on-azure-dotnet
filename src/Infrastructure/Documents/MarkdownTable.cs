namespace AgenticAi.Infrastructure.Documents;

/// <summary>Writes a table as Markdown, which models read well. The first row is the header.</summary>
internal static class MarkdownTable
{
    public static string Write(IEnumerable<IEnumerable<string>> rows)
    {
        var lines = rows.Select(row => $"| {string.Join(" | ", row.Select(Clean))} |").ToList();
        if (lines.Count > 0)
        {
            var columns = rows.First().Count();
            lines.Insert(1, $"|{string.Concat(Enumerable.Repeat("---|", columns))}");
        }

        return string.Join('\n', lines);
    }

    private static string Clean(string cell) =>
        string.Join(' ', cell.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("|", "\\|", StringComparison.Ordinal);
}
