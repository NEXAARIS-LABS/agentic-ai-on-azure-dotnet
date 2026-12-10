using AgenticAi.Web;

namespace AgenticAi.UnitTests;

public class SourceTextTests
{
    [Fact]
    public void Shows_the_rows_from_a_data_tool_as_a_table()
    {
        var blocks = SourceText.Parse(
            """
            ticket_summary returned 3 rows.

            | Status | Tickets |
            |---|---|
            | Closed | 54 |
            | Open | 16 |
            | Waiting |  |
            """);

        Assert.Collection(
            blocks,
            block => Assert.Equal("ticket_summary returned 3 rows.", Assert.IsType<TextBlock>(block).Text),
            block =>
            {
                var table = Assert.IsType<TableBlock>(block);
                Assert.Equal(["Status", "Tickets"], table.Headings);
                Assert.Equal([["Closed", "54"], ["Open", "16"], ["Waiting", ""]], table.Rows);
            });
    }

    [Fact]
    public void Leaves_a_document_passage_as_text()
    {
        const string passage = "The Kestrel helps the rider up to 15.5 miles an hour.\n\nNever jet wash a Kestrel.";

        Assert.Equal([new TextBlock(passage)], SourceText.Parse(passage));
    }

    [Fact]
    public void Keeps_escaped_bars_and_empty_cells_in_a_document_table()
    {
        // Documents write a bar inside a cell as "\|", and a row can start or end with an empty cell.
        var blocks = SourceText.Parse(
            """
            | Bike | Note | Hour |
            |---|---|---|
            | Kestrel | A \| B | 16 |
            || none | 5 |
            | Heron | | |
            """);

        var table = Assert.IsType<TableBlock>(Assert.Single(blocks));
        Assert.Equal(["Bike", "Note", "Hour"], table.Headings);
        Assert.Equal([["Kestrel", "A | B", "16"], ["", "none", "5"], ["Heron", "", ""]], table.Rows);
    }

    [Fact]
    public void Reads_a_table_without_bars_at_the_ends()
    {
        var table = Assert.IsType<TableBlock>(Assert.Single(SourceText.Parse("Bike | Hour\n:--- | ---:\nWren | 12")));

        Assert.Equal(["Bike", "Hour"], table.Headings);
        Assert.Equal([["Wren", "12"]], table.Rows);
    }

    [Fact]
    public void Leaves_a_line_that_starts_with_a_bar_as_text_unless_a_separator_follows()
    {
        Assert.Equal([new TextBlock("| not a table\nsecond line")], SourceText.Parse("| not a table\nsecond line"));
    }

    private const string Summary = """
        ticket_summary returned 3 rows.

        | Status | Tickets |
        |---|---|
        | Open | 12 |
        | Closed | 54 |
        | Waiting for customer | 3 |
        """;

    [Theory]
    [InlineData("| Closed | 54 |", 1)]
    [InlineData("|closed|54|", 1)]
    [InlineData("| Waiting  for customer | 3 |", 1)]
    [InlineData("| Open | 12 |\n| Closed | 54 |", 2)]
    [InlineData("| Status | Tickets |\n|---|---|\n| Closed | 54 |", 1)]
    [InlineData("Closed | 54", 1)]
    public void Finds_the_rows_a_quote_is_made_of(string quote, int rows) =>
        Assert.Equal(rows, SourceText.CountQuotedRows(Summary, quote));

    [Theory]
    [InlineData("There are 54 closed tickets.")]
    [InlineData("| Closed | 55 |")]
    [InlineData("| Closed | 54 | extra | cells |")]
    [InlineData("| Closed | 54 |\n| Waiting for cust")]
    [InlineData("| Open | 12 |\n| Closed | 5")]
    [InlineData("")]
    [InlineData(null)]
    public void Finds_no_rows_for_ordinary_text_or_a_row_that_isnt_there(string? quote) =>
        Assert.Equal(0, SourceText.CountQuotedRows(Summary, quote));

    [Fact]
    public void Matches_a_run_of_a_rows_cells_but_not_cells_out_of_order()
    {
        IReadOnlyList<string> row = ["Maya Patel", "Kestrel", "June 2026"];

        Assert.True(SourceText.IsQuoted(row, SourceText.QuoteRows("| Kestrel | June 2026 |")));
        Assert.False(SourceText.IsQuoted(row, SourceText.QuoteRows("| June 2026 | Kestrel |")));
        Assert.False(SourceText.IsQuoted(row, SourceText.QuoteRows("| Maya Patel | June 2026 |")));
    }

    [Fact]
    public async Task Marks_the_quoted_row_in_the_table_instead_of_showing_its_bars()
    {
        var html = await ComponentHtml.RenderAsync<AgenticAi.Web.Components.SourceView>(new() { ["Text"] = Summary, ["Quote"] = "| Closed | 54 |" });

        Assert.Contains("<tr class=\"quoted\"><td><mark>Closed</mark></td><td><mark>54</mark></td></tr>", html.Replace("\n", "").Replace(" ", "").Replace("trclass", "tr class"), StringComparison.Ordinal);
        Assert.DoesNotContain("| Closed |", html, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "class=\"quoted\""));
    }
}
