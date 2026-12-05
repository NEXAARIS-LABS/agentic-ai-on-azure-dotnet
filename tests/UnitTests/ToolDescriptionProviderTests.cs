using AgenticAi.Infrastructure.Prompts;

namespace AgenticAi.UnitTests;

public class ToolDescriptionProviderTests
{
    private const string Settings = "id: find_customer\nversion: 2\npurpose: Test\nowner: Test";

    public static TheoryData<string> Tools => new("find_customer", "list_orders", "list_tickets", "ticket_summary", "search_documents");

    [Theory]
    [MemberData(nameof(Tools))]
    public void Every_tool_has_a_description_file(string name)
    {
        var tool = ToolDescriptionProvider.Load().Find(name);

        Assert.Equal(name, tool.Name);
        Assert.NotEmpty(tool.Description);
        Assert.All(tool.Parameters.Values, description => Assert.False(string.IsNullOrWhiteSpace(description)));
    }

    [Fact]
    public void Reads_the_description_and_its_parameters()
    {
        var tool = Create($"---\n{Settings}\nparameters:\n  name: The name.\n---\nFinds a customer.\n");

        Assert.Equal("find_customer", tool.Find("find_customer").Name);
        Assert.Equal("2", tool.Find("find_customer").Version);
        Assert.Equal("Finds a customer.", tool.Find("find_customer").Description);
        Assert.Equal("The name.", tool.Find("find_customer").Parameters["name"]);
    }

    [Theory]
    [InlineData("---\nid: Find-Customer\nversion: 1\npurpose: Test\nowner: Test\n---\nFinds.", "lower case")]
    [InlineData("---\nid: find_customer\n---\nFinds.", "Version")]
    [InlineData("---\n" + Settings + "\nparamters:\n  name: x\n---\nFinds.", "paramters")]
    [InlineData("---\n" + Settings + "\n---\n", "front matter")]
    [InlineData("Finds a customer.", "front matter")]
    public void Rejects_a_file_that_cannot_be_used(string text, string problem)
    {
        var exception = Assert.Throws<InvalidDataException>(() => Create(text));

        Assert.Contains(problem, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_two_files_with_the_same_id_and_a_tool_without_a_file()
    {
        var text = $"---\n{Settings}\n---\nFinds.";

        Assert.Throws<InvalidDataException>(() => new ToolDescriptionProvider(
            new Dictionary<string, string> { ["tools/a.md"] = text, ["tools/b.md"] = text }));
        Assert.Throws<InvalidDataException>(() => Create(text).Find("list_orders"));
    }

    private static ToolDescriptionProvider Create(string text) =>
        new(new Dictionary<string, string> { ["tools/find_customer.md"] = text });
}
