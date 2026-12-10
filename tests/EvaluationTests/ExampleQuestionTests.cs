extern alias WebApp;

using System.Runtime.CompilerServices;
using System.Text.Json;
using WebApp::AgenticAi.Web;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// The page's example questions. These facts need no app or model. The gate asks every example as the role that sees it,
/// and fails unless all are answered right: see decision 23.
/// </summary>
public class ExampleQuestionTests
{
    private const string Maya = "Which bikes has Maya Patel hired?";

    private const string Kestrel = "How much does it cost to hire a Kestrel for a week?";

    private const string Refund = "How long does a refund take to reach the customer's card?";

    [Fact]
    public void Every_example_the_page_offers_has_an_expected_answer_in_the_gates_sets()
    {
        var examples = ExampleQuestions.Load(ProjectFolder());

        Assert.Equal(6, examples.Count);
        Assert.Equal(3, examples.Count(example => example.Role == ExampleQuestions.DocumentsAndData));
        Assert.All(examples, example => Assert.True(example.HasExpectedAnswer, $"\"{example.Question}\" isn't in golden-set-tools.json or golden-set.json with an expected answer."));
    }

    [Fact]
    public void Finds_no_expected_answer_for_an_example_that_isnt_in_a_set()
    {
        var branding = new BrandingOptions { DataExamples = ["Which bike was hired most often in June 2026?"] };

        var example = ExampleQuestions.Load(ProjectFolder(), branding)[0];

        Assert.False(example.HasExpectedAnswer);
        Assert.Equal("no expected answer in the gate's sets", new ExampleResult(example, Reply("I don't know.")).Problem);
    }

    [Fact]
    public void Accepts_a_data_answer_with_the_right_tool_answer_and_rows()
    {
        var example = Example(Maya);

        Assert.Null(new ExampleResult(example, Reply("Maya Patel has hired a Heron and a Kestrel.", Orders(rows: 2))).Problem);
    }

    [Theory]
    [InlineData("Maya Patel has hired a Heron and a Kestrel.", 0, "no rows")]
    [InlineData("Maya Patel has hired a Heron.", 2, "wrong answer")]
    public void Refuses_a_data_answer_without_rows_or_with_a_wrong_answer(string reply, int rows, string problem)
    {
        Assert.Equal(problem, new ExampleResult(Example(Maya), Reply(reply, Orders(rows))).Problem);
    }

    [Fact]
    public void Refuses_a_data_answer_from_the_wrong_tool()
    {
        var wrongTool = new ToolCall("list_tickets", [], 2, []);

        Assert.Equal("wrong tools", new ExampleResult(Example(Maya), Reply("Maya Patel has hired a Heron and a Kestrel.", wrongTool)).Problem);
    }

    [Fact]
    public void Refuses_a_data_answer_about_someone_else()
    {
        var otherCustomer = new ToolCall("list_orders", new() { ["customer_name"] = JsonSerializer.SerializeToElement("Lena Fox") }, 2, []);

        Assert.Equal("wrong arguments", new ExampleResult(Example(Maya), Reply("Maya Patel has hired a Heron and a Kestrel.", otherCustomer)).Problem);
    }

    [Fact]
    public void Needs_a_cited_passage_that_holds_the_answer_for_a_document_question_in_the_tools_set_too()
    {
        var example = Example(Refund, ExampleQuestions.DocumentsOnly);
        Assert.NotNull(example.Tool);
        var holds = new Passage(1, "refunds.md", "A refund reaches the customer's card within 5 working days.");
        var other = new Passage(2, "refunds.md", "Refunds are made to the card that paid.");
        var search = new ToolCall("search_documents", [], null, [holds, other]);
        const string Text = "A refund takes 5 working days.";

        Assert.Null(new ExampleResult(example, Reply(Text, [new Statement(Text, "Supported", 1)], search)).Problem);
        Assert.Equal("no cited passage with the answer", new ExampleResult(example, Reply(Text, [new Statement(Text, "Supported", 2)], search)).Problem);
    }

    [Fact]
    public void Needs_a_cited_passage_that_holds_a_document_answer()
    {
        var example = Example(Kestrel, ExampleQuestions.DocumentsOnly);
        var expected = example.Document!;
        var passage = new Passage(1, expected.Source!, $"A Kestrel costs {expected.Answer![0]} for a week.");
        var search = new ToolCall("search_documents", [], null, [passage]);
        var reply = $"It costs {expected.Answer[0]}.";

        Assert.Null(new ExampleResult(example, Reply(reply, [new Statement(reply, "Supported", 1)], search)).Problem);
        Assert.Equal("no cited passage with the answer", new ExampleResult(example, Reply(reply, [], search)).Problem);
    }

    private static ExampleQuestion Example(string question, string role = ExampleQuestions.DocumentsAndData) =>
        ExampleQuestions.Load(ProjectFolder()).Single(example => example.Question == question && example.Role == role);

    private static ToolCall Orders(int rows) =>
        new("list_orders", new() { ["customer_name"] = JsonSerializer.SerializeToElement("Maya Patel") }, rows, []);

    private static Answer Reply(string reply, params ToolCall[] tools) => Reply(reply, [], tools);

    private static Answer Reply(string reply, IReadOnlyList<Statement> statements, params ToolCall[] tools) =>
        new(reply, tools, statements, TimeSpan.Zero, TimeSpan.Zero, [], Retried: false, Flagged: false);

    private static string ProjectFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
