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
}
