using System.Text.RegularExpressions;

namespace AgenticAi.ArchitectureTests;

/// <summary>The documents that point to evidence must point to files that exist.</summary>
public partial class DocumentationTests
{
    [Theory]
    [InlineData("claims.md")]
    [InlineData("patterns.md")]
    [InlineData("prompt-engineering.md")]
    [InlineData("evaluation.md")]
    [InlineData("caf-alignment.md")]
    public void Evidence_links_resolve(string document)
    {
        var folder = Path.Combine(Repository.Root, "docs");
        var links = LinkTarget().Matches(File.ReadAllText(Path.Combine(folder, document)))
            .Select(match => match.Groups[1].Value)
            .ToList();

        Assert.NotEmpty(links);
        Assert.All(links, link => Assert.True(Path.Exists(Path.Combine(folder, link)), link));
    }

    // Relative links only, without any #fragment.
    [GeneratedRegex(@"\]\((?!https?:)([^)#]+)")]
    private static partial Regex LinkTarget();
}
