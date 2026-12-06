using System.Reflection;
using System.Xml.Linq;

namespace AgenticAi.ArchitectureTests;

/// <summary>Dependencies point inwards: outer projects may use inner ones, never the reverse.</summary>
public class DependencyRuleTests
{
    private static readonly string SourceFolder = Path.Combine(Repository.Root, "src");

    // The AppHost starts the other projects, so it has no rule.
    public static TheoryData<string, string> Rules => new()
    {
        { "Domain", "" },
        { "Application", "Domain" },
        { "Infrastructure", "Application Domain" },
        { "ApiService", "Infrastructure Application Domain ServiceDefaults Identity" },
        { "Indexer", "Infrastructure Application Domain ServiceDefaults" },
        { "McpServer", "Infrastructure Application Domain ServiceDefaults Identity" },
        // The migrator only runs SQL scripts, so it needs none of the layers.
        { "DatabaseMigrator", "ServiceDefaults" },
        { "Web", "ServiceDefaults Identity" },
        { "ServiceDefaults", "" },
        // Sign-in and tokens are a concern of the hosts, like the service defaults, so no layer uses it.
        { "Identity", "" },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void Project_references_point_inwards(string project, string allowed)
    {
        var references = ReadItems(project, "ProjectReference")
            .Select(path => Path.GetFileNameWithoutExtension(path.Replace('\\', '/')));

        Assert.Empty(references.Except(allowed.Split(' ')));
    }

    [Fact]
    public void Every_project_has_a_rule()
    {
        var projects = Directory.GetDirectories(SourceFolder).Select(Path.GetFileName).Where(name => name != "AppHost");

        Assert.Equal(
            projects.Order(StringComparer.Ordinal),
            Rules.Select(rule => rule.Data.Item1).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Domain_uses_no_packages()
    {
        Assert.Empty(ReadItems("Domain", "PackageReference"));
    }

    // Package references are transitive, so also check what the compiled code really uses.
    [Theory]
    [InlineData("AgenticAi.Domain", "System.")]
    // Agent Framework orchestrates the agents, which is application logic. See decision 17.
    [InlineData("AgenticAi.Application", "System. AgenticAi.Domain Microsoft.Extensions. Microsoft.Agents.AI")]
    public void Inner_layers_use_only_permitted_assemblies(string assembly, string permittedPrefixes)
    {
        var prefixes = permittedPrefixes.Split(' ');
        var offenders = Assembly.Load(assembly).GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => !prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)));

        Assert.Empty(offenders);
    }

    private static IEnumerable<string> ReadItems(string project, string itemType) =>
        XDocument.Load(Path.Combine(SourceFolder, project, $"{project}.csproj"))
            .Descendants(itemType)
            .Select(item => item.Attribute("Include")!.Value);
}
