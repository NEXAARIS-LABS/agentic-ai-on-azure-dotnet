using System.Text.RegularExpressions;
using AgenticAi.Application.Citations;
using AgenticAi.Web;
using AgenticAi.Web.Components;
using Citation = AgenticAi.Web.Citation;
using Statement = AgenticAi.Web.Statement;

namespace AgenticAi.UnitTests;

/// <summary>
/// The formatted answer: what it shows, that nothing the model writes becomes markup, and that each source button
/// follows its own statement. Statements are split as the API splits them.
/// </summary>
public partial class AnswerTextTests
{
    private static readonly Citation Leave = new(1, "Leave policy", "Annual leave", 2, "You get 25 days of annual leave a year.");
    private static readonly Citation Refunds = new(2, "Refunds", null, null, "Refunds take 5 working days.");

    [Fact]
    public void Shows_emphasis_lists_code_and_headings()
    {
        var blocks = AnswerText.Parse(
            """
            # Prices

            A **Kestrel** costs *less* than a ~~Merlin~~ and `kestrel-7` is its code.

            1. Pick a bike.
            2. Pay.

            - Helmet
            - Lock
            """);

        Assert.Collection(
            blocks,
            block => Assert.Equal(1, Assert.IsType<AnswerHeading>(block).Level),
            block => Assert.Collection(
                Assert.IsType<AnswerParagraph>(block).Inlines,
                inline => Assert.Equal("A ", Assert.IsType<AnswerTextRun>(inline).Text),
                inline => Assert.Equal("Kestrel", Text(Assert.IsType<AnswerStrong>(inline).Inlines)),
                inline => Assert.Equal(" costs ", Assert.IsType<AnswerTextRun>(inline).Text),
                inline => Assert.Equal("less", Text(Assert.IsType<AnswerEmphasis>(inline).Inlines)),
                inline => Assert.Equal(" than a ", Assert.IsType<AnswerTextRun>(inline).Text),
                inline => Assert.Equal("Merlin", Text(Assert.IsType<AnswerStrikethrough>(inline).Inlines)),
                inline => Assert.Equal(" and ", Assert.IsType<AnswerTextRun>(inline).Text),
                inline => Assert.Equal("kestrel-7", Assert.IsType<AnswerCodeSpan>(inline).Text),
                inline => Assert.Equal(" is its code.", Assert.IsType<AnswerTextRun>(inline).Text)),
            block =>
            {
                var list = Assert.IsType<AnswerList>(block);
                Assert.True(list.Ordered);
                Assert.Equal(2, list.Items.Count);
            },
            block => Assert.False(Assert.IsType<AnswerList>(block).Ordered));
    }

    [Fact]
    public void Shows_a_table_and_a_code_block()
    {
        var blocks = AnswerText.Parse(
            """
            | Bike | Price |
            |---|---|
            | Kestrel | £20 |

            ```
            hire --bike kestrel
            ```
            """);

        var table = Assert.IsType<AnswerTable>(blocks[0]);
        Assert.Equal([true, false], table.Rows.Select(row => row.IsHeader));
        Assert.Equal(["Kestrel", "£20"], table.Rows[1].Cells.Select(Text));
        Assert.Equal("hire --bike kestrel", Assert.IsType<AnswerCode>(blocks[1]).Text);
    }

    [Theory]
    [InlineData("<script>alert('x')</script>")]
    [InlineData("Before <script src=\"https://example.com/x.js\"></script> after.")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("A <b onclick=\"alert(1)\">bold</b> word.")]
    [InlineData("<div onmouseover=\"alert(1)\">\n<p>Block of HTML</p>\n</div>")]
    [InlineData("<iframe src=\"https://example.com\"></iframe>")]
    [InlineData("<style>body { display: none; }</style>")]
    [InlineData("<a href=\"javascript:alert(1)\">Click</a>")]
    [InlineData("<svg onload=alert(1)>")]
    public async Task Shows_HTML_from_the_model_as_text_and_never_as_markup(string answer)
    {
        var html = await RenderAsync(answer);

        Assert.DoesNotMatch(Tag(), html);
        Assert.DoesNotMatch(EventAttribute(), html);
        Assert.Contains("&lt;", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Click here](javascript:alert(1))", "Click here")]
    [InlineData("[Click here](JavaScript:alert(1) \"title\")", "Click here")]
    [InlineData("[Data](data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==)", "Data")]
    [InlineData("[Click here][evil]\n\n[evil]: javascript:alert(1)", "Click here")]
    public async Task Shows_a_link_that_isnt_a_web_address_as_its_text_alone(string answer, string text)
    {
        var html = await RenderAsync(answer);

        Assert.DoesNotContain("<a", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(text, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shows_a_web_address_as_text_that_cant_be_followed()
    {
        var html = await RenderAsync("See [the policy](https://example.com/leave) and <https://example.com/refunds>.");

        Assert.DoesNotContain("<a", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("the policy (https://example.com/leave)", html, StringComparison.Ordinal);
        Assert.Contains("https://example.com/refunds", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("![A Kestrel bike](https://example.com/kestrel.png)", "[image: A Kestrel bike]")]
    [InlineData("![](https://example.com/tracker.gif)", "[image]")]
    [InlineData("![x](javascript:alert(1))", "[image: x]")]
    public async Task Shows_an_image_as_its_description_and_never_loads_it(string answer, string shown)
    {
        var html = await RenderAsync(answer);

        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://example.com", html, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(shown, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shows_an_entity_as_the_character_it_stands_for_escaped()
    {
        var html = await RenderAsync("Use &lt;script&gt; &amp; &#60;img&#62; with care.");

        Assert.DoesNotMatch(Tag(), html);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Ends_each_statement_with_its_own_marker()
    {
        const string answer = "You get 25 days of annual leave a year. Refunds take 5 working days.";

        var blocks = AnswerText.Parse(answer, Statements(answer, 1, 2), _ => true);

        Assert.Collection(
            Assert.IsType<AnswerParagraph>(Assert.Single(blocks)).Inlines,
            inline => Assert.Equal("You get 25 days of annual leave a year.", Assert.IsType<AnswerTextRun>(inline).Text),
            inline => Assert.Equal(0, Assert.IsType<AnswerMarker>(inline).Statement),
            inline => Assert.Equal(" Refunds take 5 working days.", Assert.IsType<AnswerTextRun>(inline).Text),
            inline => Assert.Equal(1, Assert.IsType<AnswerMarker>(inline).Statement));
    }

    [Fact]
    public void Puts_each_marker_in_its_own_list_item()
    {
        const string answer = "- You get 25 days of annual leave a year.\n- Refunds take 5 working days.";

        var list = Assert.IsType<AnswerList>(Assert.Single(AnswerText.Parse(answer, Statements(answer, 1, 2), _ => true)));

        Assert.Equal([[0], [1]], list.Items.Select(item => Markers(item).ToArray()));
    }

    [Fact]
    public void Puts_a_rows_marker_in_its_last_cell_and_none_on_the_separator()
    {
        const string answer = "| Bike | Price |\n|---|---|\n| Kestrel | £20 |\n| Merlin | £30 |";
        var statements = Statements(answer, null, null, 1, 2);
        Assert.Equal(4, statements.Count);

        var table = Assert.IsType<AnswerTable>(Assert.Single(AnswerText.Parse(answer, statements, statement => statement.Source is not null)));

        Assert.Equal(3, table.Rows.Count);
        Assert.Empty(table.Rows[0].Cells.SelectMany(cell => cell.OfType<AnswerMarker>()));
        Assert.Equal([2], table.Rows[1].Cells[^1].OfType<AnswerMarker>().Select(marker => marker.Statement));
        Assert.Equal([3], table.Rows[2].Cells[^1].OfType<AnswerMarker>().Select(marker => marker.Statement));
        Assert.Equal(["Kestrel", "£30"], [Text(table.Rows[1].Cells[0]), Text(table.Rows[2].Cells[1])]);
    }

    [Fact]
    public void Moves_a_marker_out_of_code_and_puts_none_on_a_fence()
    {
        const string answer = "Run this:\n```\nhire --bike kestrel\n```\nThen pay.";
        var statements = Statements(answer, null, null, 1, null, 2);
        Assert.Equal(5, statements.Count);

        var blocks = AnswerText.Parse(answer, statements, _ => true);

        var code = Assert.IsType<AnswerCode>(blocks.Single(block => block is AnswerCode));
        Assert.Equal("hire --bike kestrel", code.Text);
        Assert.Equal([2], code.Markers);
        Assert.Equal([0, 4], blocks.OfType<AnswerParagraph>().SelectMany(paragraph => paragraph.Inlines).OfType<AnswerMarker>().Select(marker => marker.Statement));
    }

    [Fact]
    public void Keeps_a_heading_a_heading_when_its_underline_is_a_statement()
    {
        const string answer = "Prices\n---\nA Kestrel costs £20.";

        var blocks = AnswerText.Parse(answer, Statements(answer, 1, 1, 1), _ => true);

        Assert.IsType<AnswerHeading>(blocks[0]);
        Assert.Equal([0], Assert.IsType<AnswerHeading>(blocks[0]).Inlines.OfType<AnswerMarker>().Select(marker => marker.Statement));
        Assert.Equal([2], blocks.OfType<AnswerParagraph>().SelectMany(paragraph => paragraph.Inlines).OfType<AnswerMarker>().Select(marker => marker.Statement));
    }

    [Fact]
    public void Ignores_marker_characters_the_model_wrote_itself()
    {
        const string answer = "You get 25 days.\uE001 Refunds take 5 days.\uE000";

        var statements = new List<Statement>
        {
            new("You get 25 days.\uE001 ", nameof(Support.QuoteVerified), 1, "You get 25 days."),
            new("Refunds take 5 days.\uE000", nameof(Support.QuoteVerified), 2, "Refunds take 5 days."),
        };

        var blocks = AnswerText.Parse(answer, statements, statement => statement.Source == 2);

        var inlines = Assert.IsType<AnswerParagraph>(Assert.Single(blocks)).Inlines;
        Assert.Equal([1], inlines.OfType<AnswerMarker>().Select(marker => marker.Statement));
        Assert.Equal("You get 25 days. Refunds take 5 days.", Text(inlines));
    }

    [Fact]
    public void Puts_no_marker_on_a_fence_that_names_its_language()
    {
        const string answer = "Run this:\n```shell\nhire --bike kestrel\n```\nThen pay.";
        var statements = Statements(answer, null, null, 1, null, 2);
        Assert.Equal(5, statements.Count);

        var blocks = AnswerText.Parse(answer, statements, _ => true);

        var code = Assert.IsType<AnswerCode>(blocks.Single(block => block is AnswerCode));
        Assert.Equal("hire --bike kestrel", code.Text);
        Assert.Equal([2], code.Markers);
        Assert.Equal([0, 4], blocks.OfType<AnswerParagraph>().SelectMany(paragraph => paragraph.Inlines).OfType<AnswerMarker>().Select(marker => marker.Statement));
    }

    [Theory]
    [InlineData("&#xE001;")]
    [InlineData("&#xe001;")]
    [InlineData("&#57345;")]
    public void Ignores_marker_characters_the_model_wrote_as_entities(string entity)
    {
        var answer = $"The office has a cat.{entity} Refunds take 5 working days.";
        var statements = new List<Statement>
        {
            new($"The office has a cat.{entity} ", nameof(Support.Missing), null, null),
            new("Refunds take 5 working days.", nameof(Support.QuoteVerified), 2, "Refunds take 5 working days."),
        };

        var blocks = AnswerText.Parse(answer, statements, statement => statement.Source is not null);

        var inlines = Assert.IsType<AnswerParagraph>(Assert.Single(blocks)).Inlines;
        Assert.Equal([1], inlines.OfType<AnswerMarker>().Select(marker => marker.Statement));
        Assert.Equal("The office has a cat. Refunds take 5 working days.", Text(inlines));
    }

    [Fact]
    public void Adds_no_markers_when_the_statements_dont_make_up_the_answer()
    {
        var statements = new List<Statement> { new("Something else entirely.", "QuoteVerified", 1, "quote") };

        var blocks = AnswerText.Parse("You get 25 days.", statements, _ => true);

        Assert.Empty(Assert.IsType<AnswerParagraph>(Assert.Single(blocks)).Inlines.OfType<AnswerMarker>());
    }

    [Fact]
    public void Copies_the_answer_as_written_without_markers()
    {
        Assert.Equal("**25 days** of leave.", AnswerText.PlainText("  **25 days**\uE000 of leave.\uE123\n"));
    }

    [Fact]
    public async Task Shows_each_source_button_straight_after_its_statement()
    {
        const string answer = "You get 25 days of annual leave a year. The office has a cat. Refunds take 5 working days.";
        var statements = Statements(answer, 1, null, 2);

        var html = await RenderAsync(answer, statements, [Leave, Refunds]);

        var leave = html.IndexOf("a year.", StringComparison.Ordinal);
        var leaveButton = html.IndexOf("aria-label=\"Source 1: Leave policy\"", StringComparison.Ordinal);
        var cat = html.IndexOf("The office has a cat.", StringComparison.Ordinal);
        var missing = html.IndexOf("No supporting quote found", StringComparison.Ordinal);
        var refunds = html.IndexOf("Refunds take 5 working days.", StringComparison.Ordinal);
        var refundsButton = html.IndexOf("aria-label=\"Source 2: Refunds\"", StringComparison.Ordinal);
        Assert.True(leave >= 0 && leave < leaveButton && leaveButton < cat && cat < missing && missing < refunds && refunds < refundsButton, html);
    }

    // Splits as the API does, and gives each statement a source, or none for "no supporting quote found".
    private static List<Statement> Statements(string answer, params int?[] sources)
    {
        var parts = QuoteVerifier.Split(answer);
        Assert.Equal(sources.Length, parts.Count);
        return [.. parts.Select((part, index) => sources[index] is { } source
            ? new Statement(part, nameof(Support.QuoteVerified), source, part.Trim())
            : new Statement(part, nameof(Support.Missing), null, null))];
    }

    private static string Text(IEnumerable<AnswerInline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        AnswerTextRun run => run.Text,
        AnswerStrong strong => Text(strong.Inlines),
        AnswerEmphasis emphasis => Text(emphasis.Inlines),
        AnswerStrikethrough struck => Text(struck.Inlines),
        AnswerCodeSpan code => code.Text,
        _ => "",
    })).Trim();

    private static IEnumerable<int> Markers(IEnumerable<AnswerBlock> blocks) => blocks.SelectMany(block => block switch
    {
        AnswerParagraph paragraph => paragraph.Inlines.OfType<AnswerMarker>().Select(marker => marker.Statement),
        _ => [],
    });

    // Renders the page's own Answer component to HTML, as the server would send it.
    private static Task<string> RenderAsync(string answer, IReadOnlyList<Statement>? statements = null, IReadOnlyList<Citation>? sources = null) =>
        ComponentHtml.RenderAsync<Answer>(new()
        {
            [nameof(Answer.Text)] = answer,
            [nameof(Answer.Statements)] = statements ?? [],
            [nameof(Answer.Sources)] = sources ?? [],
        });

    // Any element other than those the page itself uses for an answer.
    [GeneratedRegex(@"<(?!/?(?:div|p|span|strong|em|del|code|pre|ul|ol|li|h[3-5]|blockquote|table|thead|tbody|tr|th|td|hr|br|button|section|header|mark)\b)[a-z]", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    // An event handler written as an attribute inside a tag, rather than as escaped text.
    [GeneratedRegex(@"<[^>]*\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex EventAttribute();
}
