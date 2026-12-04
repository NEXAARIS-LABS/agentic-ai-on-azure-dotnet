using AgenticAi.Application;
using AgenticAi.Infrastructure.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace AgenticAi.IntegrationTests;

internal static class Ollama
{
    /// <summary>Skips the test when Ollama isn't running or doesn't have the configured model.</summary>
    public static async Task SkipIfUnavailableAsync(IServiceProvider services)
    {
        var endpoint = services.GetRequiredService<IOptions<ModelProviderOptions>>().Value.Endpoint!;
        var model = services.GetRequiredService<IOptions<ModelOptions>>().Value.Name;

        try
        {
            using var ollama = new OllamaApiClient(endpoint);
            var models = await ollama.ListLocalModelsAsync(TestContext.Current.CancellationToken);
            Assert.SkipUnless(models.Any(local => local.Name == model), $"Ollama does not have {model}.");
        }
        catch (HttpRequestException)
        {
            Assert.Skip($"Ollama is not running at {endpoint}.");
        }
    }
}
