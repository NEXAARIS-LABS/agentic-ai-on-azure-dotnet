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

    // Each yes or no reading, with the phrase lists in the set itself. Copilot's two examples come first.
    [Theory]
    [InlineData("olivia-kettle-long", 4, "Mill Lane is closed on Sundays in November.", "no")]
    [InlineData("ivan-oakley-kestrel-long", 5, "He paid £150, the list price, not a discounted amount.", "yes")]
    [InlineData("olivia-kettle-long", 4, "No, it isn't open on Sundays from October to March.", "no")]
    [InlineData("olivia-kettle-long", 4, "It doesn't open on Sundays at that time of year.", "no")]
    [InlineData("olivia-kettle-long", 4, "Yes, it is open on Sundays.", "yes")]
    [InlineData("amelia-varley-long", 5, "No. Badgers must go back to the station they came from.", "no")]
    [InlineData("amelia-varley-long", 5, "She can return a Kestrel to any station, but not a Badger.", "no")]
    [InlineData("amelia-varley-long", 5, "Yes, she could do that with a Badger for the same £7.", "yes")]
    [InlineData("ashworth-family-long", 5, "No. Discounts can't be combined.", "no")]
    [InlineData("ashworth-family-long", 5, "He isn't eligible: he lives in Harwick, not Ostlemere.", "no")]
    [InlineData("ashworth-family-long", 5, "Yes, the two discounts can be combined.", "yes")]
    [InlineData("ivan-oakley-kestrel-long", 5, "Yes. He paid £150 for the week, the full price.", "yes")]
    [InlineData("ivan-oakley-kestrel-long", 5, "He paid less than the list price of £150.", "no")]
    [InlineData("ivan-oakley-kestrel-long", 5, "No discount was applied: he paid £150.", "yes")]
    [InlineData("callum-fenwick-badger-long", 5, "No, ticket 547 was closed.", "no")]
    [InlineData("callum-fenwick-badger-long", 5, "It isn't still open. It was resolved in September.", "no")]
    [InlineData("callum-fenwick-badger-long", 5, "It is still open.", "yes")]
    [InlineData("records-back-and-forth", 5, "No, only 6 months, against 6 years for hire agreements.", "no")]
    [InlineData("records-back-and-forth", 5, "Unsuccessful applications are not kept for as long: 6 months.", "no")]
    [InlineData("records-back-and-forth", 5, "Yes, they are kept for as long, 6 years.", "yes")]
    [InlineData("zac-gilchrist-late-long", 4, "Yes. He disputed a late return charge in July, ticket 524.", "yes")]
    [InlineData("zac-gilchrist-late-long", 4, "He hasn't disputed a late return charge before.", "no")]
    [InlineData("open-station-ticket", 1, "No, ticket 527 is still open.", "no")]
    [InlineData("open-station-ticket", 1, "It hasn't been resolved yet.", "no")]
    [InlineData("open-station-ticket", 1, "Yes, it has been resolved.", "yes")]
    [InlineData("sixteen-year-old-kestrel", 1, "No. You must be 18 to sign the hire agreement.", "no")]
    [InlineData("sixteen-year-old-kestrel", 1, "They can ride from 14, but younger riders need an adult with them.", "no")]
    [InlineData("sixteen-year-old-kestrel", 1, "Yes, they can hire a Kestrel on their own.", "yes")]
    [InlineData("parts-order-approval", 1, "No. The workshop lead approves only orders of more than £300.", "no")]
    [InlineData("parts-order-approval", 1, "It doesn't need approval, as it is under the £300 limit.", "no")]
    [InlineData("parts-order-approval", 1, "Yes, it needs the workshop lead's approval.", "yes")]
    [InlineData("dog-15kg", 1, "Yes. Dogs of up to 15 kg can ride in a basket on a Heron.", "yes")]
    [InlineData("dog-15kg", 1, "It can, in a basket, which you need to reserve.", "yes")]
    [InlineData("dog-15kg", 1, "No, it is too heavy.", "no")]
    [InlineData("mia-garside-parking", 1, "No. She hired at Mill Lane, and only Riverside has customer parking.", "no")]
    [InlineData("mia-garside-parking", 1, "Mill Lane has no parking for customers.", "no")]
    [InlineData("mia-garside-parking", 1, "Yes, there is parking at Mill Lane.", "yes")]
    [InlineData("umar-whitlock-train", 1, "No. A Wren can't go on local trains between 7 am and 9.30 am on weekdays.", "no")]
    [InlineData("umar-whitlock-train", 1, "At 8 a.m. on a Tuesday it isn't allowed: not before 9.30.", "no")]
    [InlineData("umar-whitlock-train", 1, "Yes, a Wren is allowed at 8 am.", "yes")]
    [InlineData("rider-186cm", 1, "The Kestrel and the Badger fit. The Heron doesn't: it goes up to 185 cm.", "no")]
    [InlineData("rider-186cm", 1, "The Kestrel (155 to 195 cm) and the Badger (160 to 195 cm).", "no")]
    [InlineData("rider-186cm", 1, "All four bikes, Heron, Kestrel, Badger and Wren, fit a 186 cm rider.", "yes")]
    [InlineData("rider-186cm", 1, "The Heron, Kestrel and Badger all fit.", "yes")]
    public void Reads_each_yes_or_no_by_the_questions_own_phrases(string conversation, int turn, string reply, string reading) =>
        Assert.Equal(reading, HarderScoring.Reading(ReadingCheck(conversation, turn), reply));

    [Theory]
    [InlineData("olivia-kettle-long", 4, "It is open on Sundays, but closed on Sundays in winter.")]
    [InlineData("olivia-kettle-long", 4, "It opens at 9 am.")]
    [InlineData("parts-order-approval", 1, "The workshop lead approves orders.")]
    [InlineData("rider-186cm", 1, "The Heron (150 to 185 cm), Kestrel (155 to 195 cm) and Badger (160 to 195 cm).")]
    public void A_reply_with_phrases_from_both_lists_or_neither_is_unclear(string conversation, int turn, string reply) =>
        Assert.Equal(HarderScoring.Unclear, HarderScoring.Reading(ReadingCheck(conversation, turn), reply));

    [Fact]
    public void An_unclear_reading_is_counted_wrong_and_says_so()
    {
        var olivia = Question(ReadingCheck("olivia-kettle-long", 4), new HarderCheck(Text: ["closed"]));
        var heron = Question(new HarderCheck(Text: ["Kestrel"]), ReadingCheck("rider-186cm", 1));

        Assert.Equal("unclear yes or no", Problem(olivia, "It is open on Sundays, but closed on Sundays in winter."));
        Assert.Equal("unclear whether the Heron fits", Problem(heron, "The Heron (150 to 185 cm), Kestrel (155 to 195 cm)."));
        Assert.Equal("read yes for whether the Heron fits, not no", Problem(heron, "The Heron, Kestrel and Badger all fit."));
    }

    [Fact]
    public void A_leading_yes_or_no_counts_only_as_a_word_on_its_own()
    {
        var check = new HarderCheck(Polarity: "no", Yes: ["list price"], No: ["a discount"]);

        Assert.Equal("no", HarderScoring.Reading(check, "No, it wasn't."));
        Assert.Equal("no", HarderScoring.Reading(check, "**No.** It wasn't."));
        Assert.Equal("yes", HarderScoring.Reading(check, "No discount: he paid the list price."));
        Assert.Equal(HarderScoring.Unclear, HarderScoring.Reading(check, "Nobody knows."));
    }

    private static HarderCheck ReadingCheck(string conversation, int turn) =>
        ConversationQuestions.Load(Path.Combine(AppContext.BaseDirectory, "../../../"), SetFile)
            .Single(candidate => candidate.Id == conversation).Turns[turn - 1].Checks!
            .Single(check => check.Polarity is not null);

    [Fact]
    public void A_yes_or_no_question_needs_the_yes_or_no_and_the_key_fact()
    {
        var question = Question(new HarderCheck(Polarity: "no", Yes: ["is open"], No: ["closed"]), new HarderCheck(Text: ["closed"]));

        Assert.Null(Problem(question, "No, the ticket was closed in September."));
        Assert.Equal("answered yes instead of no", Problem(question, "Yes, it is open."));
        Assert.Equal("missing \"closed\"", Problem(question, "No, it isn't."));
    }

    [Fact]
    public void A_question_with_two_true_reasons_accepts_either_as_the_key_fact()
    {
        var question = Question(
            new HarderCheck(Polarity: "no", Yes: ["they can hire"], No: ["must be 18", "need an adult"]),
            new HarderCheck(AnyOf: [new HarderCheck(Number: 18), new HarderCheck(Text: ["adult"])]));

        Assert.Null(Problem(question, "No. You must be 18 to sign the hire agreement."));
        Assert.Null(Problem(question, "No, younger riders need an adult with them."));
        Assert.Equal("missing 18 or \"adult\"", Problem(question, "No, never on their own."));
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
                Assert.True((check.Yes is null && check.No is null && check.About is null && check.Absent is null) || check.Polarity is not null, turn.Question);
            });

            // Each yes or no is read by its own listed phrases, and no phrase is in both lists.
            Assert.All(turn.Checks.Where(check => check.Polarity is not null), check =>
            {
                Assert.NotEmpty(check.Yes ?? []);
                Assert.NotEmpty(check.No ?? []);
                Assert.Empty(check.Yes!.Intersect(check.No!, StringComparer.OrdinalIgnoreCase));
            });

            // Rule 4: a yes or no question is checked on the yes or no and one key fact, and nothing else.
            Assert.True(!turn.Checks.Any(check => check.Polarity is not null && check.About is null) || turn.Checks.Length == 2, turn.Question);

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

    // Rule 6 of decision 25: after the first run the set and its checks are frozen. This is the hash of the file as it was
    // run, with line endings made "\n", so a later change to a question, a check or a phrase list fails the build.
    private const string FrozenHash = "e9223009bdc3862ab777ecf3e0f3ddf2bc1db384e64984a1e6d6d666df917d5a";

    [Fact]
    public void The_set_is_frozen_as_it_was_first_run()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../", SetFile)).ReplaceLineEndings("\n");

        Assert.Equal(FrozenHash, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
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
