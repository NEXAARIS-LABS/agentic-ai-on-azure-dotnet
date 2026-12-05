using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AgenticAi.Application.Tools;

/// <summary>Writes a data result as text that the model reads and the quote check searches.</summary>
internal static class ResultTable
{
    private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");

    public static string Write(string tool, DataToolResult result)
    {
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{tool} returned {Rows(result.RowCount)}.");
        if (result.HasMore)
        {
            text.Append(" More rows matched than were returned.");
        }

        if (result.Rows.Count == 0)
        {
            return text.ToString();
        }

        var columns = result.Rows[0].Keys.ToList();
        text.Append("\n\n| ").AppendJoin(" | ", columns.Select(Heading)).Append(" |\n|")
            .Append(string.Concat(Enumerable.Repeat("---|", columns.Count)));
        foreach (var row in result.Rows)
        {
            text.Append("\n| ").AppendJoin(" | ", columns.Select(column => Value(row.GetValueOrDefault(column)))).Append(" |");
        }

        return text.ToString();
    }

    private static string Rows(int count) => count == 1 ? "1 row" : $"{count} rows";

    // customerName becomes "Customer name".
    private static string Heading(string name)
    {
        var words = new StringBuilder();
        foreach (var letter in name)
        {
            words.Append(char.IsUpper(letter) && words.Length > 0 ? $" {char.ToLowerInvariant(letter)}" : letter);
        }

        return words.Length == 0 ? name : char.ToUpperInvariant(words[0]) + words.ToString(1, words.Length - 1);
    }

    // Written the way people write them, so that the figures in an answer match: 150, not 150.0, and 3 August 2026.
    private static string Value(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetDecimal().ToString("0.##", CultureInfo.InvariantCulture),
        JsonValueKind.String when DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", out var date) =>
            date.ToString("d MMMM yyyy", British),
        JsonValueKind.String => value.GetString()!.Replace('|', '/').ReplaceLineEndings(" "),
        JsonValueKind.True => "yes",
        JsonValueKind.False => "no",
        _ => "",
    };
}
