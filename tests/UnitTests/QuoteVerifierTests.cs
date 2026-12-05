using AgenticAi.Application;
using AgenticAi.Application.Citations;

namespace AgenticAi.UnitTests;

public class QuoteVerifierTests
{
    private const string Table = "| Bike | 2 hours | Week |\n|---|---|---|\n| Heron | £8 | £75 |\n| Kestrel | £16 | £150 |";

    private static readonly Citation[] Sources =
    [
        new(1, "leave.docx", null, null, "You get 25 days of leave a year. Book at least 14 days ahead."),
        new(2, "prices.md", null, null, $"Prices include VAT.\n\n{Table}\n\nA full day ends when we close."),
        new(3, "faq.md", null, null, "You get 25 days of leave a year."),
    ];

    [Theory]
    [InlineData("You get 25 days.", "you get  25 DAYS of leave a year", 1)] // Case and spacing don't matter. The best-ranked source wins.
    [InlineData("A Kestrel costs £150 a week.", "| Kestrel | £16 | £150 |", 2)]
    [InlineData("A Kestrel costs £16 for 2 hours.", "Kestrel | £16 | £150", 2)] // The 2 is in the header.
    [InlineData("A Kestrel costs £150 a week.", "| Bike | 2 hours | Week |\n|---|---|---|\n| Kestrel | £16 | £150 |", 2)] // Rows can be apart.
    public void Finds_the_source_that_holds_the_quote(string statement, string quote, int source)
    {
        Assert.Equal(source, QuoteVerifier.FindSource(statement, quote, Sources)?.Number);
    }

    [Theory]
    [InlineData("You get 25 days.", "You get 25 days of holiday")] // Invented.
    [InlineData("You get 30 days.", "You get 25 days of leave a year.")] // The figure is wrong.
    [InlineData("A Kestrel costs £160 a week.", "| Kestrel | £16 | £150 |")]
    [InlineData("You get 25 days.", "25 days")] // Too short to mean anything.
    [InlineData("You get 25 days.", "get 25 days of leave a ye")] // Part of a word.
    [InlineData("You get 25 days.", "")]
    public void Rejects_a_quote_that_does_not_support_the_statement(string statement, string quote)
    {
        Assert.Null(QuoteVerifier.FindSource(statement, quote, Sources));
    }

    [Fact]
    public void Rejects_a_figure_whose_decimal_point_was_changed_in_the_quote()
    {
        Citation[] sources = [new(1, "prices.md", null, null, "The late fee is £1.50 a day.")];

        Assert.Null(QuoteVerifier.FindSource("The late fee is £150 a day.", "The late fee is £1,50 a day.", sources));
        Assert.NotNull(QuoteVerifier.FindSource("The late fee is £1.50 a day.", "The late fee is £1.50 a day.", sources));
    }

    [Fact]
    public void Accepts_a_short_quote_only_when_it_is_a_whole_table_row()
    {
        Citation[] sources = [new(1, "ticket_summary", null, null, "| Status | Tickets |\n|---|---|\n| Closed | 54 |\n| Open | 16 |")];

        Assert.NotNull(QuoteVerifier.FindSource("There are 54 closed tickets.", "| Closed | 54 |", sources));
        Assert.Null(QuoteVerifier.FindSource("There are 54 closed tickets.", "54", sources));
    }

    [Theory]
    [InlineData("| kestrel | £16 | £150 |]},", "Kestrel | £16 | £150")]
    [InlineData("| Bike | 2 hours | Week |\n|---|---|---|\n| Kestrel | £16 | £150 |", "Bike | 2 hours | Week\nKestrel | £16 | £150")]
    public void Shows_the_text_of_the_source_instead_of_the_models_copy(string quote, string shown)
    {
        Assert.Equal(shown, QuoteVerifier.CopyFrom(Sources[1].Text, quote));
    }

    [Theory]
    [InlineData("It closes at 9.30 am. Bring a helmet!  Is that all?", 3)]
    [InlineData("Prices:\n- Heron: £8\n- Kestrel: £16", 3)]
    [InlineData("", 1)]
    public void Statements_join_back_into_the_exact_reply(string reply, int count)
    {
        var statements = QuoteVerifier.Split(reply);

        Assert.Equal(count, statements.Count);
        Assert.Equal(reply, string.Concat(statements));
    }
}
