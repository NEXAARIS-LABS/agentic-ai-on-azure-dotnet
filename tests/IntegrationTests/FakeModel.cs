using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AgenticAi.IntegrationTests;

/// <summary>Stands in for Ollama, so that these tests also run in CI. Structured requests get their own reply.</summary>
internal sealed class FakeModel : IAsyncDisposable
{
    private readonly WebApplication _server = WebApplication.CreateSlimBuilder().Build();

    private FakeModel(string reply, string structuredReply)
    {
        _server.Urls.Add("http://127.0.0.1:0");
        _server.MapPost("/api/chat", (JsonElement request) =>
        {
            var isStructured = request.TryGetProperty("format", out var format) && format.ValueKind is JsonValueKind.Object;
            return Results.Text(JsonSerializer.Serialize(new
            {
                model = "test",
                message = new { role = "assistant", content = isStructured ? structuredReply : reply },
                done = true,
            }) + "\n");
        });
    }

    public string Endpoint => _server.Urls.Single();

    public static async Task<FakeModel> StartAsync(string reply, string structuredReply)
    {
        var model = new FakeModel(reply, structuredReply);
        await model._server.StartAsync(TestContext.Current.CancellationToken);
        return model;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();
}
