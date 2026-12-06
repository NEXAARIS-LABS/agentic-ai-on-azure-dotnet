using System.Text.Json;
using AgenticAi.AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace AgenticAi.DataTests;

/// <summary>How the app answers by default on each model profile, as decision 20 sets out. Starts nothing.</summary>
public class ChatModeTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("SingleAgent", "True", "--Ollama:Profile=small")]
    [InlineData("SingleAgent", "True", "--Ollama:Profile=local-gpu")]
    [InlineData("MultiAgent", "True", "--Ollama:Profile=small", "--Chat:Mode=MultiAgent")]
    [InlineData("SingleAgentVerified", "True", "--Ollama:Profile=local-gpu", "--Chat:Mode=SingleAgentVerified")]
    [InlineData("SingleAgent", "false", "--Ollama:Profile=local-gpu", "--Chat:Mode=SingleAgent", "--Chat:LookupRule=false")]
    [InlineData("SingleAgent", "True", "--ModelProvider:Provider=Foundry", "--Model:Name=chat", "--Embedding:Model=embedding")]
    [InlineData("SingleAgent", "False", "--Ollama:Profile=custom", "--ModelProfiles:custom:Chat=chat", "--ModelProfiles:custom:Embedding=embedding", "--ModelProfiles:custom:ChatMode=SingleAgent")]
    public async Task Gives_the_api_the_profiles_defaults_unless_others_are_chosen(string mode, string lookupRule, params string[] args)
    {
        var environment = await EnvironmentAsync(args);

        Assert.Equal(mode, environment["Chat__Mode"]);
        Assert.Equal(lookupRule, environment["Chat__LookupRule"]);
    }

    [Fact]
    public async Task Passes_the_rewrite_to_the_api_only_when_set()
    {
        var on = await EnvironmentAsync("--Chat:RewriteFollowUps=true");
        var off = await EnvironmentAsync();

        Assert.Equal("true", on["Chat__RewriteFollowUps"]);
        Assert.DoesNotContain("Chat__RewriteFollowUps", off.Keys);
    }

    [Fact]
    public async Task Passes_the_usage_limits_to_the_api_only_when_set()
    {
        var on = await EnvironmentAsync("--Limits:QuestionsPerMinute=1000", "--Limits:DailyTokens=100000000");
        var off = await EnvironmentAsync();

        Assert.Equal("1000", on["Limits__QuestionsPerMinute"]);
        Assert.Equal("100000000", on["Limits__DailyTokens"]);
        Assert.DoesNotContain(off.Keys, key => key.StartsWith("Limits__", StringComparison.Ordinal));
    }

    [Fact]
    public void A_fresh_clone_uses_the_small_profile()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "AppHost", "appsettings.json")));

        Assert.Equal("small", settings.RootElement.GetProperty("Ollama").GetProperty("Profile").GetString());
        Assert.False(settings.RootElement.TryGetProperty("Chat", out _), "A Chat:Mode in the settings would override every profile.");
    }

    // The API's environment variables as the AppHost sets them.
    private static async Task<Dictionary<string, object>> EnvironmentAsync(params string[] args)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), args, Cancellation);
        var api = builder.Resources.OfType<IResourceWithEnvironment>().Single(resource => resource.Name == "api");

        // Publish mode describes references without allocating their endpoints, so nothing needs to run.
        var context = new EnvironmentCallbackContext(
            new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish), api, cancellationToken: Cancellation);
        foreach (var callback in api.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        return context.EnvironmentVariables;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "AgenticAi.slnx")))
        {
            directory = directory.Parent ?? throw new DirectoryNotFoundException("The repository root wasn't found.");
        }

        return directory.FullName;
    }
}
