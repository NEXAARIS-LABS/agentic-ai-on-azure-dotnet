using System.Text.Json;
using AgenticAi.Application.Tools;

namespace AgenticAi.UnitTests;

public class ResultTableTests
{
    [Fact]
    public void Writes_the_rows_as_a_table_that_people_and_the_quote_check_can_read()
    {
        var result = new DataToolResult(
            [
                Row(("orderId", 1001), ("customerName", "Maya Patel"), ("startsOn", "2026-08-03"), ("price", 150.0m), ("paid", true)),
                Row(("orderId", 1002), ("customerName", "A | B\nC"), ("startsOn", "not a date"), ("price", 18.5m), ("paid", false)),
            ],
            RowCount: 2,
            HasMore: true);

        Assert.Equal(
            """
            list_orders returned 2 rows. More rows matched than were returned.

            | Order id | Customer name | Starts on | Price | Paid |
            |---|---|---|---|---|
            | 1001 | Maya Patel | 3 August 2026 | 150 | yes |
            | 1002 | A / B C | not a date | 18.5 | no |
            """.ReplaceLineEndings("\n"),
            ResultTable.Write("list_orders", result));
    }

    [Fact]
    public void Says_when_nothing_matched()
    {
        Assert.Equal("find_customer returned 0 rows.", ResultTable.Write("find_customer", new DataToolResult([], 0, false)));
    }

    [Fact]
    public void Leaves_a_missing_cell_empty()
    {
        var result = new DataToolResult([Row(("status", "Open"), ("tickets", 16)), Row(("status", "Closed"))], 2, false);

        Assert.EndsWith("| Closed |  |", ResultTable.Write("ticket_summary", result), StringComparison.Ordinal);
    }

    private static Dictionary<string, JsonElement> Row(params (string Name, object Value)[] cells) =>
        cells.ToDictionary(cell => cell.Name, cell => JsonSerializer.SerializeToElement(cell.Value));
}
