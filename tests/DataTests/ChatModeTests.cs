using System.Text.Json;
using AgenticAi.AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace AgenticAi.DataTests;

/// <summary>Which path answers by default on each model profile, as decision 20 sets out. Starts nothing.</summary>
public class ChatModeTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("SingleAgent", "--Ollama:Profile=small")]
    [InlineData("MultiAgent", "--Ollama:Profile=local-gpu")]
    [InlineData("SingleAgentVerified", "--Ollama:Profile=small", "--Chat:Mode=SingleAgentVerified")]
    [InlineData("SingleAgent", "--Ollama:Profile=local-gpu", "--Chat:Mode=SingleAgent")]
    [InlineData("MultiAgent", "--ModelProvider:Provider=Foundry", "--Model:Name=chat", "--Embedding:Model=embedding")]
    public async Task Gives_the_api_the_profiles_path_unless_one_is_chosen(string expected, params string[] args)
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

        Assert.Equal(expected, context.EnvironmentVariables["Chat__Mode"]);
    }

    [Fact]
    public void A_fresh_clone_uses_the_small_profile()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "AppHost", "appsettings.json")));

        Assert.Equal("small", settings.RootElement.GetProperty("Ollama").GetProperty("Profile").GetString());
        Assert.False(settings.RootElement.TryGetProperty("Chat", out _), "A Chat:Mode in the settings would override every profile.");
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
