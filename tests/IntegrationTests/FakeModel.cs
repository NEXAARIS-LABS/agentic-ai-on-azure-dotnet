using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// Stands in for Ollama, so that these tests also run in CI. Structured requests get their own reply. While the request
/// offers tools, the model asks for the tool calls it was given, one per request, before it replies.
/// </summary>
internal sealed class FakeModel : IAsyncDisposable
{
    private readonly WebApplication _server = WebApplication.CreateSlimBuilder().Build();
    private int _calls;

    private FakeModel(string reply, string structuredReply, ToolRequest[] toolCalls)
    {
        _server.Urls.Add("http://127.0.0.1:0");
        _server.MapPost("/api/chat", (JsonElement request) =>
        {
            Requests.Enqueue(request.Clone());
            var isStructured = request.TryGetProperty("format", out var format) && format.ValueKind is JsonValueKind.Object;
            var offersTools = request.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0;
            var call = !isStructured && offersTools && _calls < toolCalls.Length ? toolCalls[_calls++] : null;
            object message = call is null
                ? new { role = "assistant", content = isStructured ? structuredReply : reply }
                : new
                {
                    role = "assistant",
                    content = "",
                    tool_calls = new[] { new { function = new { name = call.Name, arguments = call.Arguments } } },
                };
            return Results.Text(JsonSerializer.Serialize(new { model = "test", message, done = true }) + "\n");
        });
    }

    public string Endpoint => _server.Urls.Single();

    /// <summary>Every request the model received, in order.</summary>
    public ConcurrentQueue<JsonElement> Requests { get; } = [];

    public static async Task<FakeModel> StartAsync(string reply, string structuredReply, params ToolRequest[] toolCalls)
    {
        var model = new FakeModel(reply, structuredReply, toolCalls);
        await model._server.StartAsync(TestContext.Current.CancellationToken);
        return model;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();
}

internal sealed record ToolRequest(string Name, Dictionary<string, object?> Arguments)
{
    public static ToolRequest Search(string query) => new("search_documents", new() { ["query"] = query });
}
