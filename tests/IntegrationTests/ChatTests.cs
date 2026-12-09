using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using AgenticAi.Application.Tools;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

        using var response = await PostAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("data: ", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sends_each_tool_call_then_the_text_then_the_citations()
    {
        await using var model = await FakeModel.StartAsync(
            "You get 25 days.", """{"quotes":["You get 25 days of annual leave a year"]}""", ToolRequest.Search("annual leave"));
        using var client = CreateClient(model);

        var events = await ReadEventsAsync(await PostAsync(client));

        Assert.Equal(["session", "tool", "message", "usage", "checking", "citations"], events.Select(item => item.EventType));
        var tool = JsonSerializer.Deserialize<JsonElement>(events[1].Data);
        Assert.Equal("search_documents", tool.GetProperty("name").GetString());
        Assert.Equal("annual leave", tool.GetProperty("arguments").GetProperty("query").GetString());
        Assert.Equal(1, tool.GetProperty("rowCount").GetInt32());
        Assert.Equal("document-1.md", tool.GetProperty("sources")[0].GetProperty("source").GetString());
        Assert.Equal("You get 25 days.", events[2].Data);
        var statement = Assert.Single(JsonSerializer.Deserialize<JsonElement[]>(events[5].Data)!);
        Assert.Equal("QuoteVerified", statement.GetProperty("support").GetString());
        Assert.Equal(1, statement.GetProperty("source").GetInt32());
    }

    [Fact]
    public async Task Marks_the_standard_refusal_with_a_refused_event_before_the_citations()
    {
        await using var model = await FakeModel.StartAsync(
            "This was not found in the documents or the data.", """{"quotes":[]}""", ToolRequest.Search("kestrels at mill lane"));
        using var client = CreateClient(model);

        var events = await ReadEventsAsync(await PostAsync(client));

        Assert.Equal(["session", "tool", "message", "usage", "refused", "checking", "citations"], events.Select(item => item.EventType));
        var statement = Assert.Single(JsonSerializer.Deserialize<JsonElement[]>(events[^1].Data)!);
        Assert.Equal("NotNeeded", statement.GetProperty("support").GetString());
    }

    [Fact]
    public async Task Sends_no_refused_event_for_an_answer_that_also_states_a_fact()
    {
        await using var model = await FakeModel.StartAsync(
            "This was not found in the documents or the data. You get 25 days.",
            """{"quotes":["", "You get 25 days of annual leave a year"]}""",
            ToolRequest.Search("annual leave"));
        using var client = CreateClient(model);

        var events = await ReadEventsAsync(await PostAsync(client));

        Assert.DoesNotContain(events, item => item.EventType == "refused");
    }

    [Fact]
    public async Task Sends_no_refused_event_for_the_refusal_shown_in_place_of_an_empty_reply()
    {
        await using var model = await FakeModel.StartAsync("", """{"quotes":[]}""");
        using var client = CreateClient(model);

        var events = await ReadEventsAsync(await PostAsync(client));

        Assert.Contains(events, item => item.EventType == "notice" && item.Data == "empty-reply");
        Assert.Contains(events, item => item.EventType == "message" && item.Data.StartsWith("This was not found", StringComparison.Ordinal));
        Assert.DoesNotContain(events, item => item.EventType == "refused");
    }

    [Fact]
    public async Task Shows_the_arguments_and_row_count_of_a_data_tool_and_checks_quotes_against_its_rows()
    {
        await using var model = await FakeModel.StartAsync(
            "Anna Cole has 2 open tickets.",
            """{"quotes":["list_tickets returned 2 rows."]}""",
            new ToolRequest("list_tickets", new() { ["customer_name"] = "Anna Cole" }));
        using var client = CreateClient(model);

        var events = await ReadEventsAsync(await PostAsync(client));

        var tool = JsonSerializer.Deserialize<JsonElement>(events[1].Data);
        Assert.Equal("list_tickets", tool.GetProperty("name").GetString());
        Assert.Equal("Anna Cole", tool.GetProperty("arguments").GetProperty("customer_name").GetString());
        Assert.Equal(2, tool.GetProperty("rowCount").GetInt32());
        Assert.Contains("| 538 | Anna Cole | Open | Gears slip on a Kestrel |", tool.GetProperty("sources")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        var statement = Assert.Single(JsonSerializer.Deserialize<JsonElement[]>(events[^1].Data)!);
        Assert.Equal("QuoteVerified", statement.GetProperty("support").GetString());

        // Ollama gets the tool's name with its result, and the result once encoded, not as a JSON string.
        var result = model.Requests.SelectMany(request => request.GetProperty("messages").EnumerateArray())
            .First(message => message.GetProperty("role").GetString() == "tool");
        Assert.Equal("list_tickets", result.GetProperty("tool_name").GetString());
        using var content = JsonDocument.Parse(result.GetProperty("content").GetString()!);
        Assert.Equal(JsonValueKind.Object, content.RootElement.GetProperty("Result").ValueKind);
    }

    [Fact]
    public async Task Stops_offering_tools_after_the_last_round_so_the_model_has_to_answer()
    {
        // The model would keep searching for ever.
        await using var model = await FakeModel.StartAsync(
            "You get 25 days.", """{"quotes":[]}""", [.. Enumerable.Repeat(ToolRequest.Search("leave"), 20)]);
        using var client = CreateClient(model, ("Model:MaxToolRounds", "3"));

        var events = await ReadEventsAsync(await PostAsync(client));

        Assert.Equal(3, events.Count(item => item.EventType == "tool"));
        Assert.Contains(events, item => item.EventType == "message" && item.Data == "You get 25 days.");
        var chat = model.Requests.Where(request => !request.TryGetProperty("format", out var format) || format.ValueKind is not JsonValueKind.Object).ToList();
        Assert.Equal(4, chat.Count);
        Assert.False(chat[^1].TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0);
    }

    [Fact]
    public async Task Says_when_the_data_is_unavailable_and_still_answers_from_the_documents()
    {
        await using var model = await FakeModel.StartAsync(
            "You get 25 days.", """{"quotes":["You get 25 days of annual leave a year"]}""", ToolRequest.Search("annual leave"));
        using var configured = factory.WithWebHostBuilder(host => host
            .UseSetting("ModelProvider:Endpoint", model.Endpoint)
            .ConfigureTestServices(services => services.AddSingleton<IDataTools>(new FixedDataTools(available: false))));
        using var client = configured.CreateClient();

        var events = await ReadEventsAsync(await PostAsync(client));

        Assert.Equal(["session", "notice", "tool", "message", "usage", "checking", "citations"], events.Select(item => item.EventType));
        Assert.Equal("data-unavailable", events[1].Data);
        var offered = model.Requests.First().GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("function").GetProperty("name").GetString());
        Assert.Equal(["search_documents"], offered);
    }

    [Fact]
    public async Task Remembers_the_conversation_so_that_a_follow_up_makes_sense()
    {
        await using var model = await FakeModel.StartAsync("Anna Cole has 2 open tickets.", """{"quotes":[]}""");
        using var client = CreateClient(model);

        var first = await ReadEventsAsync(await PostAsync(client, "How many tickets does Anna Cole have?"));
        var session = JsonSerializer.Deserialize<JsonElement>(first[0].Data).GetProperty("sessionId").GetString();
        var second = await ReadEventsAsync(await PostAsync(client, "What are they about?", session));

        Assert.Equal("session", second[0].EventType);
        Assert.Equal(session, JsonSerializer.Deserialize<JsonElement>(second[0].Data).GetProperty("sessionId").GetString());
        var sent = model.Requests.Last(request => !request.TryGetProperty("format", out var format) || format.ValueKind is not JsonValueKind.Object)
            .GetProperty("messages").EnumerateArray()
            .Where(message => message.GetProperty("role").GetString() is "user" or "assistant")
            .Select(message => message.GetProperty("content").GetString())
            .ToList();
        Assert.Equal(["How many tickets does Anna Cole have?", "Anna Cole has 2 open tickets.", "What are they about?"], sent);
    }

    [Fact]
    public async Task Starts_a_new_conversation_for_an_unknown_session()
    {
        await using var model = await FakeModel.StartAsync("Hello.", """{"quotes":[]}""");
        using var client = CreateClient(model);

        var events = await ReadEventsAsync(await PostAsync(client, "Hello", "0123456789abcdef0123456789abcdef"));

        var sent = model.Requests.First().GetProperty("messages").EnumerateArray()
            .Count(message => message.GetProperty("role").GetString() is "user" or "assistant");
        Assert.Equal(1, sent);
        Assert.Equal("session", events[0].EventType);
    }

    [Theory]
    [InlineData("not-a-session", "Hello")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", "Hello")]
    [InlineData(null, " ")]
    public async Task Rejects_an_invalid_session_or_an_empty_message(string? sessionId, string message)
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/chat", new { sessionId, message }, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Has_nothing_to_resume_for_an_unknown_run()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync("/chat/runs/0123456789abcdef0123456789abcdef/resume", null, Cancellation);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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
        var logged = new StartupFailures();
        using var invalid = factory.WithWebHostBuilder(host => host
            .UseSetting(setting, value)
            .ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(logged)));

        var thrown = Record.Exception(invalid.CreateClient);

        // WebApplicationFactory throws the app's own error, or, when the failed host has already been disposed,
        // ObjectDisposedException. Either way the host logged its error first (see StartupFailures).
        Assert.True(thrown is OptionsValidationException or ObjectDisposedException, $"Unexpected: {thrown}");
        var failure = thrown as OptionsValidationException ?? logged.Logged.OfType<OptionsValidationException>().FirstOrDefault();
        Assert.NotNull(failure);
        Assert.Contains(setting.Split(':')[^1], failure.Message, StringComparison.Ordinal);
    }

    private HttpClient CreateClient(FakeModel model, params (string Key, string Value)[] settings)
    {
        var configured = factory.WithWebHostBuilder(host =>
        {
            host.UseSetting("ModelProvider:Endpoint", model.Endpoint);
            foreach (var (key, value) in settings)
            {
                host.UseSetting(key, value);
            }
        });
        return configured.CreateClient();
    }

    private static async Task<List<SseItem<string>>> ReadEventsAsync(HttpResponseMessage response)
    {
        using (response)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
            return await SseParser.Create(stream).EnumerateAsync(Cancellation).ToListAsync(Cancellation);
        }
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string message = "Reply with the word hello.", string? sessionId = null) =>
        client.PostAsJsonAsync("/chat", new { sessionId, message }, Cancellation);
}
