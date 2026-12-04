using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgenticAi.IntegrationTests;

public class ChatTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ollama_answers_a_question()
    {
        await Ollama.SkipIfUnavailableAsync(factory.Services);
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, "user");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("data: ", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sends_the_sources_then_the_text_then_the_citations()
    {
        await using var model = await FakeModel.StartAsync(
            "You get 25 days.", """{"quotes":["You get 25 days of annual leave a year"]}""");
        using var configured = factory.WithWebHostBuilder(host => host.UseSetting("ModelProvider:Endpoint", model.Endpoint));
        using var client = configured.CreateClient();

        using var response = await PostAsync(client, "user");
        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        var events = await SseParser.Create(stream).EnumerateAsync(Cancellation).ToListAsync(Cancellation);

        Assert.Equal(["sources", "message", "checking", "citations"], events.Select(item => item.EventType));
        Assert.Equal("You get 25 days.", events[1].Data);
        var statement = Assert.Single(JsonSerializer.Deserialize<JsonElement[]>(events[3].Data)!);
        Assert.Equal("QuoteVerified", statement.GetProperty("support").GetString());
        Assert.Equal(1, statement.GetProperty("source").GetInt32());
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
    [InlineData("Model:MaxHistoryTokens", "0")]
    [InlineData("ModelProvider:Endpoint", "/openai/v1/")]
    public void Invalid_settings_stop_the_app_at_start_up(string setting, string value)
    {
        using var invalid = factory.WithWebHostBuilder(host => host.UseSetting(setting, value));

        Assert.Throws<OptionsValidationException>(invalid.CreateClient);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string speaker) =>
        client.PostAsJsonAsync(
            "/chat", new { messages = new[] { new { speaker, text = "Reply with the word hello." } } }, Cancellation);
}
