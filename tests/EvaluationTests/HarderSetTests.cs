using System.Text.Json;

namespace AgenticAi.EvaluationTests;

/// <summary>The harder set's scoring rules from decision 25, and checks that the set itself is well formed. None of these ask a model.</summary>
public class HarderSetTests
{
    private const string SetFile = "harder-set.json";

    private static readonly string[] Kinds = ["data", "documents", "both", "neither"];

    private static readonly string[] ToolNames = ["search_documents", "find_customer", "list_orders", "list_tickets", "ticket_summary"];

    private static Answer Reply(
        string text, IReadOnlyList<ToolCall>? tools = null, IReadOnlyList<Statement>? statements = null, bool refused = false) =>
        new(text, tools ?? [], statements ?? [], TimeSpan.Zero, TimeSpan.Zero, [], false, false, Refused: refused);

    private static ToolQuestion Question(params HarderCheck[] checks) => new("documents", "A question?", null, null, null, null, checks);

    private static ToolQuestion Question(string[][] cites, params HarderCheck[] checks) =>
        new("documents", "A question?", null, null, null, null, checks, cites);

    private static string? Problem(ToolQuestion question, string reply, bool refused = false) =>
        new ToolResult(question, Reply(reply, refused: refused)).Problem;

    [Theory]
    [InlineData("It costs £60 a day.", true)]
    [InlineData("It costs 60.", true)]
    [InlineData("(60) is the answer", true)]
    [InlineData("It costs £60.00 a day.", true)]
    [InlineData("It costs £160 a day.", false)]
    [InlineData("It costs £600 a day.", false)]
    [InlineData("It costs £60.50 a day.", false)]
    [InlineData("It costs 1.60 a day.", false)]
    [InlineData("It costs 1,600 a day.", false)]
    [InlineData("It costs £1,060 a day.", false)]
    public void Matches_a_number_as_a_number(string reply, bool matches) =>
        Assert.Equal(matches, HarderScoring.HasNumber(reply, 60, null));

    [Theory]
    [InlineData("They pay £91.80 altogether.", true)]
    [InlineData("They pay £91.8 altogether.", true)]
    [InlineData("They pay £ 91.80 altogether.", true)]
    [InlineData("They pay 91.80 pounds altogether.", true)]
    [InlineData("They pay **£91.80** altogether.", true)]
    [InlineData("They pay 91.80 altogether.", false)]
    [InlineData("They pay £191.80 altogether.", false)]
    [InlineData("They pay €91.80 altogether.", false)]
    public void Requires_the_currency_when_the_check_names_one(string reply, bool matches) =>
        Assert.Equal(matches, HarderScoring.HasNumber(reply, 91.80m, "£"));

    [Theory]
    [InlineData("It goes about 45 miles.", "miles", 45, true)]
    [InlineData("A 45-mile range.", "miles", 45, true)]
    [InlineData("It goes for about 45 minutes.", "miles", 45, false)]
    [InlineData("It goes about 45.", "miles", 45, false)]
    [InlineData("Charging takes four hours.", "hours", 4, true)]
    [InlineData("A 4-hour charge.", "hours", 4, true)]
    [InlineData("Every six months.", "months", 6, true)]
    [InlineData("Every 6 years.", "months", 6, false)]
    [InlineData("It gives 15% off.", "%", 15, true)]
    [InlineData("It gives 15 per cent off.", "%", 15, true)]
    [InlineData("Within 10 working days.", "working days", 10, true)]
    [InlineData("Within 10 days.", "working days", 10, false)]
    [InlineData("Its maximum load is 130 kg.", "kg", 130, true)]
    [InlineData("Its maximum load is 130kg.", "kg", 130, true)]
    public void Requires_the_unit_when_the_check_names_one(string reply, string unit, int number, bool matches) =>
        Assert.Equal(matches, HarderScoring.HasNumber(reply, number, unit));

    [Theory]
    [InlineData("She completed four hires.", true)]
    [InlineData("She completed 4.", true)]
    [InlineData("She completed 14 hires.", false)]
    [InlineData("She completed 4.5 hires.", false)]
    public void A_count_needs_no_unit_and_may_be_written_in_words(string reply, bool matches) =>
        Assert.Equal(matches, HarderScoring.HasNumber(reply, 4, null));

    [Theory]
    [InlineData("It closes at 4 pm.", true)]
    [InlineData("It closes at 4pm.", true)]
    [InlineData("It closes at 4 p.m.", true)]
    [InlineData("It closes at 4.00 pm.", true)]
    [InlineData("It closes at 4:00 PM.", true)]
    [InlineData("It closes at 16:00.", true)]
    [InlineData("Open 10 am to 4 pm.", true)]
    [InlineData("It closes at 4 am.", false)]
    [InlineData("It closes at 4.", false)]
    [InlineData("It closes at 14:00.", false)]
    [InlineData("It costs £16.00.", false)]
    public void Matches_a_time_of_day_however_it_is_written(string reply, bool matches) =>
        Assert.Equal(matches, HarderScoring.Passes(new HarderCheck(Time: "16:00"), Reply(reply)));

    [Fact]
    public void Reads_a_time_without_am_or_pm_on_the_24_hour_clock()
    {
        Assert.True(HarderScoring.Passes(new HarderCheck(Time: "09:30"), Reply("Not before 9.30 on weekdays.")));
        Assert.True(HarderScoring.Passes(new HarderCheck(Time: "09:30"), Reply("Not before 9:30 am on weekdays.")));
        Assert.False(HarderScoring.Passes(new HarderCheck(Time: "09:30"), Reply("Not before 9.30 pm.")));
    }

    [Theory]
    [InlineData("The ticket is open.", "open", true)]
    [InlineData("The ticket is **Open**.", "open", true)]
    [InlineData("The ticket was reopened.", "open", false)]
    [InlineData("The ticket is closed.", "open", false)]
    [InlineData("It is the customer’s choice.", "customer's", true)]
    [InlineData("Ask the privacy team.", "privacy team", true)]
    public void Matches_words_as_whole_words(string reply, string variant, bool matches) =>
        Assert.Equal(matches, HarderScoring.ContainsWords(reply, variant));

    [Fact]
    public void A_refusal_is_scored_on_the_refused_event_not_on_its_wording()
    {
        var question = Question(new HarderCheck(Refused: true));
        const string Refusal = "This was not found in the documents or the data.";

        Assert.Null(Problem(question, Refusal, refused: true));
        Assert.Equal("didn't refuse", Problem(question, Refusal, refused: false));
        Assert.Equal("didn't refuse", Problem(question, "The documents don't say how many there are."));
    }

    [Fact]
    public void A_refusal_to_a_question_with_an_answer_is_wrong_even_if_a_check_would_pass()
    {
        var question = Question(new HarderCheck(Text: ["documents"]));

        Assert.Equal("refused", Problem(question, "This was not found in the documents or the data.", refused: true));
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
    [InlineData("At 8 a.m. on a Tuesday it can't go on the train.", "no")]
    [InlineData("At 8 am on a Tuesday, e.g. in the rush, it can't go.", "no")]
    public void Reads_the_yes_or_no_from_the_first_sentence(string reply, string polarity) =>
        Assert.Equal(polarity, Reply(reply).Polarity);

    [Fact]
    public void A_yes_or_no_question_needs_the_yes_or_no_and_the_key_fact()
    {
        var question = Question(new HarderCheck(Polarity: "no"), new HarderCheck(Text: ["closed"]));

        Assert.Null(Problem(question, "No, the ticket was closed in September."));
        Assert.Equal("answered yes instead of no", Problem(question, "Yes, it is open. An earlier one was closed."));
        Assert.Equal("missing \"closed\"", Problem(question, "No, it isn't."));
    }

    [Fact]
    public void A_question_with_two_true_reasons_accepts_either_as_the_key_fact()
    {
        var question = Question(
            new HarderCheck(Polarity: "no"),
            new HarderCheck(AnyOf: [new HarderCheck(Number: 18), new HarderCheck(Text: ["adult"])]));

        Assert.Null(Problem(question, "No. You must be 18 to sign the hire agreement."));
        Assert.Null(Problem(question, "No, younger riders need an adult with them."));
        Assert.Equal("missing 18 or \"adult\"", Problem(question, "No, they can't."));
    }

    [Fact]
    public void Citations_are_reported_on_their_own_and_dont_decide_whether_the_answer_is_correct()
    {
        var question = Question([["bike-guide.pdf"]], new HarderCheck(Number: 45, Unit: "miles"));
        ToolCall[] search = [new("search_documents", [], null, [new Passage(1, "bike-guide.pdf", "about 45 miles"), new Passage(2, "hire-faq.md", "text")])];

        var cited = new ToolResult(question, Reply("About 45 miles.", search, [new Statement("About 45 miles.", "QuoteVerified", 1)]));
        var wrongSource = new ToolResult(question, Reply("About 45 miles.", search, [new Statement("About 45 miles.", "QuoteVerified", 2)]));
        var uncited = new ToolResult(question, Reply("About 45 miles.", search));

        Assert.True(cited.IsCorrect);
        Assert.True(cited.CitesExpected);
        Assert.True(wrongSource.IsCorrect);
        Assert.False(wrongSource.CitesExpected);
        Assert.True(uncited.IsCorrect);
        Assert.False(uncited.CitesExpected);
        Assert.Null(new ToolResult(Question(new HarderCheck(Number: 45)), Reply("45")).CitesExpected);
    }

    [Fact]
    public void A_citation_counts_only_on_a_statement_that_gives_the_answer()
    {
        var question = Question([["bike-guide.pdf"]], new HarderCheck(Number: 45, Unit: "miles"));
        ToolCall[] search = [new("search_documents", [], null, [new Passage(1, "bike-guide.pdf", "45 miles, 4 hours"), new Passage(2, "list_tickets", "20 miles")])];
        Statement[] statements = [new("It lasts about 45 miles.", "Missing", null), new("It takes 4 hours to charge.", "QuoteVerified", 1)];

        Assert.False(new ToolResult(question, Reply("It lasts about 45 miles. It takes 4 hours to charge.", search, statements)).CitesExpected);
    }

    [Fact]
    public void Rows_from_a_data_tool_are_cited_by_the_tools_name()
    {
        var question = Question([["list_tickets"]], new HarderCheck(Text: ["open"]));
        ToolCall[] lookup = [new("list_tickets", [], 1, [new Passage(1, "list_tickets", "Open")])];

        Assert.True(new ToolResult(question, Reply("It is still open.", lookup, [new Statement("It is still open.", "QuoteVerified", 1)])).CitesExpected);
    }

    [Fact]
    public void Leaves_the_older_sets_scored_as_their_results_were()
    {
        // The older sets match text anywhere, so their saved results stay comparable with new runs.
        var older = new ToolQuestion("documents", "A question?", null, null, [["60"]], null);

        Assert.True(new ToolResult(older, Reply("It costs £160 a day.")).IsCorrect);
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

        static ToolQuestion Asking(ExpectedTool tool) => new("data", "A question?", [tool], null, null, null, [new HarderCheck(Text: ["open"])]);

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
            Assert.Null(turn.Answers);
            Assert.Null(turn.Forbidden);
            Assert.NotNull(turn.Checks);
            Assert.NotEmpty(turn.Checks);
            Assert.All(turn.Checks.SelectMany(check => check.AnyOf ?? []), fact => Assert.True(fact.IsFact && fact.AnyOf is null, turn.Question));
            Assert.All(turn.Checks.Concat(turn.Checks.SelectMany(check => check.AnyOf ?? [])), check =>
            {
                Assert.True(check.Kinds == 1, $"{turn.Question}: each check sets exactly one kind.");
                Assert.True(check.Text is null || (check.Text.Length > 0 && check.Text.All(variant => !string.IsNullOrWhiteSpace(variant))), turn.Question);
                Assert.True(check.Unit is null || (check.Number is not null && HarderScoring.Units.ContainsKey(check.Unit)), $"{turn.Question}: {check.Unit}");
                Assert.True(check.Time is null || TimeOnly.TryParseExact(check.Time, "HH:mm", out _), turn.Question);
                Assert.True(check.Polarity is null or "yes" or "no", turn.Question);
            });

            // Rule 4: a yes or no question is checked on the yes or no and one key fact, and nothing else.
            Assert.True(!turn.Checks.Any(check => check.Polarity is not null) || turn.Checks.Length == 2, turn.Question);

            // Rule 1: only a question that nothing answers expects a refusal, and it is checked on that alone.
            Assert.Equal(turn.Kind == "neither", turn.Checks.Any(check => check.Refused));
            Assert.True(turn.Kind != "neither" || turn.Checks.Length == 1, turn.Question);

            Assert.All(turn.Tools ?? [], tool => Assert.Contains(tool.Name, ToolNames));
            Assert.All(turn.Allowed ?? [], tool => Assert.Contains(tool, ToolNames));
            Assert.All(turn.Tools ?? [], tool => Assert.True(tool.MayAdd is null || tool.Name == "list_tickets", turn.Question));
            Assert.All(turn.Cites ?? [], group => Assert.All(group, source =>
                Assert.True(documents.Contains(source) || ToolNames.Contains(source), $"{turn.Question} cites {source}, which isn't a document or a tool.")));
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
