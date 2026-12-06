using AgenticAi.Application.Prompts;
using AgenticAi.Infrastructure.Prompts;

namespace AgenticAi.UnitTests;

public class PromptProviderTests
{
    private const string Settings = "id: greeting\nversion: 3\npurpose: Test\nowner: Test\nmax_output_tokens: 50";
    private static readonly PromptDefinition Greeting = new("greeting", ["name"]);

    // The guard's criteria are not prompts for a chat model, so they have their own test below.
    public static TheoryData<string> Needed => new(PromptDefinition.All.Select(definition => definition.Id).Where(id => !id.StartsWith("guard-", StringComparison.Ordinal)));

    public static TheoryData<string> GuardCriteria => new(PromptDefinition.All.Select(definition => definition.Id).Where(id => id.StartsWith("guard-", StringComparison.Ordinal)));

    [Theory]
    [MemberData(nameof(Needed))]
    public void Every_prompt_is_complete_and_follows_the_structure(string id)
    {
        var definition = PromptDefinition.All.Single(definition => definition.Id == id);

        var prompt = PromptProvider.Load().Render(definition, definition.Variables.ToDictionary(name => name, _ => "value"));

        Assert.DoesNotContain("{{", prompt.Text, StringComparison.Ordinal);
        Assert.Equal(
            ["# Role", "# Scope", "# Rules", "# Output format", "# Refuse"],
            prompt.Text.Split('\n').Where(line => line.StartsWith('#')));
    }

    /// <summary>
    /// A guard criterion goes to Granite Guardian as its system message: either one of its built-in names, or one
    /// paragraph that says what meets the criterion.
    /// </summary>
    [Theory]
    [MemberData(nameof(GuardCriteria))]
    public void Every_guard_criterion_is_a_built_in_name_or_one_paragraph(string id)
    {
        var definition = PromptDefinition.All.Single(definition => definition.Id == id);

        var criterion = PromptProvider.Load().Render(definition, new Dictionary<string, string>()).Text;

        Assert.DoesNotContain('\n', criterion);
        Assert.True(
            criterion is "jailbreak" or "harm" || criterion.Contains("meets the criterion", StringComparison.Ordinal),
            $"{id} is neither a built-in criterion nor says what meets the criterion.");
    }

    [Fact]
    public void Fills_in_variables_and_reads_settings()
    {
        var provider = Create($"---\n{Settings}\ntemperature: 0.2\ntop_p: 0.9\n---\nHello {{{{name}}}}.");

        var prompt = provider.Render(Greeting, new Dictionary<string, string> { ["name"] = "Ada {{name}}" });

        Assert.Equal(new Prompt("greeting", "3", "Hello Ada {{name}}.", 0.2f, 0.9f, 50), prompt);
    }

    [Theory]
    [InlineData("---\n" + Settings + "\n---\nHello {{nmae}}.", "nmae")]
    [InlineData("---\n" + Settings + "\ntemperature: 9\n---\nHello.", "Temperature")]
    [InlineData("---\n" + Settings + "\ntemprature: 1\n---\nHello.", "temprature")]
    [InlineData("---\nid: greeting\n---\nHello.", "Version")]
    [InlineData("Hello.", "front matter")]
    [InlineData("---\n" + Settings + "\n---\n", "front matter")]
    public void Rejects_a_prompt_that_cannot_be_used(string text, string problem)
    {
        var exception = Assert.Throws<InvalidDataException>(() => Create(text));

        Assert.Contains(problem, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_a_missing_prompt()
    {
        Assert.Throws<InvalidDataException>(() => new PromptProvider(new Dictionary<string, string>(), [Greeting]));
    }

    private static PromptProvider Create(string text) =>
        new(new Dictionary<string, string> { ["greeting.md"] = text }, [Greeting]);
}
