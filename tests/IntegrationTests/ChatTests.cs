using System.Net;
using System.Net.Http.Json;
using AgenticAi.Application;
using AgenticAi.Infrastructure.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace AgenticAi.IntegrationTests;

public class ChatTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ollama_answers_a_question()
    {
        await SkipWithoutOllamaAsync();
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, "user");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("data: ", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("system")]
    [InlineData("assistant")]
    public async Task A_caller_cannot_speak_for_the_system_or_the_assistant(string speaker)
    {
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, speaker);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("Ollama", "ollama")]
    [InlineData("Foundry", "openai")]
    public void The_provider_is_chosen_by_configuration(string provider, string expected)
    {
        using var configured = factory.WithWebHostBuilder(host => host.UseSetting("ModelProvider:Provider", provider));

        var metadata = configured.Services.GetRequiredService<IChatClient>().GetService<ChatClientMetadata>();

        Assert.Equal(expected, metadata?.ProviderName);
    }

    [Theory]
    [InlineData("Model:Temperature", "9")]
    [InlineData("ModelProvider:Endpoint", "/openai/v1/")]
    public void Invalid_settings_stop_the_app_at_start_up(string setting, string value)
    {
        using var invalid = factory.WithWebHostBuilder(host => host.UseSetting(setting, value));

        Assert.Throws<OptionsValidationException>(invalid.CreateClient);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string speaker) =>
        client.PostAsJsonAsync(
            "/chat", new { messages = new[] { new { speaker, text = "Reply with the word hello." } } }, Cancellation);

    private async Task SkipWithoutOllamaAsync()
    {
        var endpoint = factory.Services.GetRequiredService<IOptions<ModelProviderOptions>>().Value.Endpoint!;
        var model = factory.Services.GetRequiredService<IOptions<ModelOptions>>().Value.Name;

        try
        {
            using var ollama = new OllamaApiClient(endpoint);
            var models = await ollama.ListLocalModelsAsync(Cancellation);
            Assert.SkipUnless(models.Any(local => local.Name == model), $"Ollama does not have {model}.");
        }
        catch (HttpRequestException)
        {
            Assert.Skip($"Ollama is not running at {endpoint}.");
        }
    }
}
