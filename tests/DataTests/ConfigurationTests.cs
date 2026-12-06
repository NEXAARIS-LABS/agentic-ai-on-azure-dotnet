using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AgenticAi.DataTests;

/// <summary>Checks on the committed configuration files. Starts nothing.</summary>
public partial class ConfigurationTests
{
    private static readonly string[] SettingsFolders = ["src", "tests"];

    [Fact]
    public void The_entra_data_api_builder_config_differs_only_in_its_authentication_and_role()
    {
        var development = Read("src", "AppHost", "dab-config.json");
        var entra = Read("src", "AppHost", "entra", "dab-config.json");

        Assert.Equal("Unauthenticated", Authentication(development)["provider"]!.GetValue<string>());
        Assert.Equal("EntraID", Authentication(entra)["provider"]!.GetValue<string>());
        Assert.Equal("@env('DAB_JWT_AUDIENCE')", Authentication(entra)["jwt"]!["audience"]!.GetValue<string>());
        Assert.Equal("@env('DAB_JWT_ISSUER')", Authentication(entra)["jwt"]!["issuer"]!.GetValue<string>());
        Assert.All(Roles(development), role => Assert.Equal("anonymous", role));
        Assert.All(Roles(entra), role => Assert.Equal("Data.Read", role));
        Assert.Equal(4, Roles(entra).Count);

        // Everything else is the same, so a change to one file that isn't made to the other fails here.
        Assert.Equal(Normalised(development).ToJsonString(), Normalised(entra).ToJsonString());
    }

    [Fact]
    public void No_settings_file_holds_a_secret()
    {
        var root = RepositoryRoot();
        var files = SettingsFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "appsettings*.json", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(files);

        var found = files.SelectMany(file => Values(JsonNode.Parse(File.ReadAllText(file)), "")
            .Where(pair => SecretName().IsMatch(pair.Path) || SecretValue().IsMatch(pair.Value))
            .Select(pair => $"{Path.GetRelativePath(root, file)}: {pair.Path}"));

        Assert.Empty(found);
    }

    private static JsonObject Authentication(JsonNode config) => config["runtime"]!["host"]!["authentication"]!.AsObject();

    private static List<string> Roles(JsonNode config) =>
        [.. config["entities"]!.AsObject()
            .SelectMany(entity => entity.Value!["permissions"]!.AsArray())
            .Select(permission => permission!["role"]!.GetValue<string>())];

    // The config without its authentication, and with each entity's role replaced, so that the rest can be compared.
    private static JsonNode Normalised(JsonNode config)
    {
        var copy = config.DeepClone();
        copy["runtime"]!["host"]!.AsObject().Remove("authentication");
        foreach (var entity in copy["entities"]!.AsObject())
        {
            foreach (var permission in entity.Value!["permissions"]!.AsArray())
            {
                permission!["role"] = "role";
            }
        }

        return copy;
    }

    // Every string value in a settings file, with its path.
    private static IEnumerable<(string Path, string Value)> Values(JsonNode? node, string path) => node switch
    {
        JsonObject item => item.SelectMany(property => Values(property.Value, $"{path}:{property.Key}")),
        JsonArray items => items.SelectMany((item, index) => Values(item, $"{path}:{index}")),
        JsonValue value when value.GetValueKind() is JsonValueKind.String && value.GetValue<string>().Length > 0 =>
            [(path.TrimStart(':'), value.GetValue<string>())],
        _ => [],
    };

    private static JsonNode Read(params string[] path) => JsonNode.Parse(File.ReadAllText(Path.Combine([RepositoryRoot(), .. path])))!;

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "AgenticAi.slnx")))
        {
            directory = directory.Parent ?? throw new DirectoryNotFoundException("The repository root wasn't found.");
        }

        return directory.FullName;
    }

    // A setting named like a secret that has a value. Secrets come from user-secrets locally, and Key Vault in Azure.
    [GeneratedRegex("(secret|password|key|connectionstring)", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    // A value shaped like a secret, whatever the setting is called: a key in a connection string, or a token.
    [GeneratedRegex(@"(AccountKey=|SharedAccessKey=|Password=|Pwd=|eyJ[A-Za-z0-9_-]{10,}\.)", RegexOptions.IgnoreCase)]
    private static partial Regex SecretValue();
}
