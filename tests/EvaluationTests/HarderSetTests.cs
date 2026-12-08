using System.Text.Json;

namespace AgenticAi.EvaluationTests;

/// <summary>The harder set's stricter scoring, and checks that the set itself is well formed. None of these ask a model.</summary>
public class HarderSetTests
{
    private const string SetFile = "harder-set.json";

    private static readonly string[] Kinds = ["data", "documents", "both", "neither"];

    private static readonly string[] ToolNames = ["search_documents", "find_customer", "list_orders", "list_tickets", "ticket_summary"];

    private static Answer Reply(string text, IReadOnlyList<ToolCall>? tools = null, IReadOnlyList<Statement>? statements = null) =>
        new(text, tools ?? [], statements ?? [], TimeSpan.Zero, TimeSpan.Zero, [], false, false);

    private static ToolQuestion Question(string answer, bool figures = true, string? polarity = null, string[][]? cites = null) =>
        new("documents", "A question?", null, null, [[answer]], null, polarity, cites, figures);

    [Theory]
    [InlineData("It costs £60 a day.", true)]
    [InlineData("It costs 60.", true)]
    [InlineData("(60) is the answer", true)]
    [InlineData("It costs £160 a day.", false)]
    [InlineData("It costs £600 a day.", false)]
    [InlineData("It costs £60.50 a day.", false)]
    [InlineData("It costs 1.60 a day.", false)]
    [InlineData("It costs 1,600 a day.", false)]
    public void Matches_a_figure_as_a_whole_number(string reply, bool matches) =>
        Assert.Equal(matches, new ToolResult(Question("60"), Reply(reply)).IsCorrect);

    [Fact]
    public void Matches_a_figure_with_its_decimals_and_currency()
    {
        Assert.True(new ToolResult(Question("91.80"), Reply("They pay £91.80 altogether.")).IsCorrect);
        Assert.False(new ToolResult(Question("91.80"), Reply("They pay £191.80 altogether.")).IsCorrect);
    }

    [Fact]
    public void Leaves_the_older_sets_scored_as_their_results_were()
    {
        // The older sets match text anywhere, so their saved results stay comparable with new runs.
        Assert.True(new ToolResult(Question("60", figures: false), Reply("It costs £160 a day.")).IsCorrect);
    }

    [Theory]
    [InlineData("No, it is closed on Sundays.", "no")]
    [InlineData("**No.** Mill Lane is closed on Sundays.", "no")]
    [InlineData("It isn't open on Sundays from October to March.", "no")]
    [InlineData("Mill Lane is closed on Sundays, so it can't be.", "no")]
    [InlineData("None of the stations opens then.", "no")]
    [InlineData("Yes, but not before 9.30 am on weekdays.", "yes")]
    [InlineData("A dog of up to 15 kg can ride in a basket on a Heron.", "yes")]
    [InlineData("He paid £150, the list price. It wasn't discounted.", "yes")]
    public void Reads_the_yes_or_no_from_the_first_sentence(string reply, string polarity) =>
        Assert.Equal(polarity, Reply(reply).Polarity);

    [Fact]
    public void A_yes_or_no_question_needs_the_right_answer_as_well_as_the_key_fact()
    {
        var question = Question("closed", polarity: "no");

        Assert.Null(new ToolResult(question, Reply("No, the ticket was closed in September.")).Problem);
        Assert.Equal("answered yes instead of no", new ToolResult(question, Reply("Yes, it is open. An earlier one was closed.")).Problem);
        Assert.Equal("wrong answer", new ToolResult(question, Reply("No, it isn't.")).Problem);
    }

    [Fact]
    public void A_question_about_sources_that_disagree_must_cite_the_right_one()
    {
        var question = Question("45", cites: [["bike-guide.pdf"]]);
        ToolCall[] search = [new("search_documents", [], null, [new Passage(1, "bike-guide.pdf", "about 45 miles"), new Passage(2, "hire-faq.md", "text")])];

        Assert.Null(new ToolResult(question, Reply("About 45 miles.", search, [new Statement("About 45 miles.", "QuoteVerified", 1)])).Problem);
        Assert.Equal(
            "didn't cite bike-guide.pdf",
            new ToolResult(question, Reply("About 45 miles.", search, [new Statement("About 45 miles.", "QuoteVerified", 2)])).Problem);
        Assert.Equal("didn't cite bike-guide.pdf", new ToolResult(question, Reply("About 45 miles.", search)).Problem);
    }

    [Fact]
    public void Rows_from_a_data_tool_are_cited_by_the_tools_name()
    {
        var question = Question("open", cites: [["list_tickets"]]);
        ToolCall[] lookup = [new("list_tickets", [], 1, [new Passage(1, "list_tickets", "Open")])];

        Assert.True(new ToolResult(question, Reply("It is still open.", lookup, [new Statement("It is still open.", "QuoteVerified", 1)])).IsCorrect);
    }

    [Fact]
    public void A_status_filter_that_may_be_added_doesnt_make_the_arguments_wrong()
    {
        Dictionary<string, string> expected = new() { ["customer_name"] = "Max Ashworth" };
        var call = new ToolCall(
            "list_tickets",
            new() { ["customer_name"] = JsonSerializer.SerializeToElement("Max Ashworth"), ["status"] = JsonSerializer.SerializeToElement("open") },
            1,
            []);

        static ToolQuestion Asking(ExpectedTool tool) => new("data", "A question?", [tool], null, [], null);

        Assert.True(new ToolResult(Asking(new("list_tickets", expected, ["status"])), Reply("", [call])).HasRightArguments);
        Assert.False(new ToolResult(Asking(new("list_tickets", expected)), Reply("", [call])).HasRightArguments);
    }

    [Fact]
    public void The_set_is_well_formed()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "../../../");
        var conversations = ConversationQuestions.Load(folder, SetFile);
        var documents = Directory.EnumerateFiles(Path.Combine(folder, "../../samples/documents")).Select(Path.GetFileName).ToHashSet();
        var turns = conversations.SelectMany(conversation => conversation.Turns).ToList();

        Assert.Equal(conversations.Count, conversations.Select(conversation => conversation.Id).Distinct().Count());
        Assert.True(conversations.Count(conversation => conversation.Turns.Length >= 5) >= 5, "Issue 16 asks for conversations of 5 turns or more.");
        Assert.All(turns, turn =>
        {
            Assert.Contains(turn.Kind, Kinds);
            Assert.NotEmpty(turn.Answers);
            Assert.All(turn.Answers, group => Assert.NotEmpty(group));
            Assert.True(turn.Polarity is null or "yes" or "no", turn.Question);
            Assert.All(turn.Tools ?? [], tool => Assert.Contains(tool.Name, ToolNames));
            Assert.All(turn.Allowed ?? [], tool => Assert.Contains(tool, ToolNames));
            Assert.All(turn.Tools ?? [], tool => Assert.True(tool.MayAdd is null || tool.Name == "list_tickets", turn.Question));
            Assert.All(turn.Cites ?? [], group => Assert.All(group, source =>
                Assert.True(documents.Contains(source) || ToolNames.Contains(source), $"{turn.Question} cites {source}, which isn't a document or a tool.")));
            Assert.True(turn.Kind != "neither" || turn.Answers.SelectMany(group => group).Contains("not found"), turn.Question);
        });
    }

    [Fact]
    public void Asks_about_the_hires_and_tickets_of_customers_that_no_other_set_asks_about()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "../../../");
        var others = string.Concat(Directory.EnumerateFiles(folder, "*.json")
            .Where(file => Path.GetFileName(file) is not SetFile and not "gate-baseline.json")
            .Concat(Directory.EnumerateFiles(Path.Combine(folder, "../IntegrationTests"), "*.json"))
            .Select(File.ReadAllText));
        var customers = ConversationQuestions.Load(folder, SetFile)
            .SelectMany(conversation => conversation.Turns)
            .SelectMany(turn => turn.Tools ?? [])
            .Where(tool => tool.Name is "list_orders" or "list_tickets")
            .Select(tool => tool.Arguments!["customer_name"])
            .Distinct();

        Assert.All(customers, customer => Assert.DoesNotContain(customer, others));
    }
}
