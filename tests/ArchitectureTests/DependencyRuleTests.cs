using System.Reflection;
using System.Xml.Linq;

namespace AgenticAi.ArchitectureTests;

/// <summary>Dependencies point inwards: outer projects may use inner ones, never the reverse.</summary>
public class DependencyRuleTests
{
    private static readonly string SourceFolder = Path.Combine(Repository.Root, "src");

    [Theory]
    [InlineData("Domain", "")]
    [InlineData("Application", "Domain")]
    [InlineData("Infrastructure", "Application Domain")]
    [InlineData("ApiService", "Infrastructure Application Domain ServiceDefaults")]
    [InlineData("Indexer", "Infrastructure Application Domain ServiceDefaults")]
    [InlineData("Web", "ServiceDefaults")]
    [InlineData("ServiceDefaults", "")]
    public void Project_references_point_inwards(string project, string allowed)
    {
        var references = ReadItems(project, "ProjectReference")
            .Select(path => Path.GetFileNameWithoutExtension(path.Replace('\\', '/')));

        Assert.Empty(references.Except(allowed.Split(' ')));
    }

    [Fact]
    public void Domain_uses_no_packages()
    {
        Assert.Empty(ReadItems("Domain", "PackageReference"));
    }

    // Package references are transitive, so also check what the compiled code really uses.
    [Theory]
    [InlineData("AgenticAi.Domain", "System.")]
    [InlineData("AgenticAi.Application", "System. AgenticAi.Domain Microsoft.Extensions.")]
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
