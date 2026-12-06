using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// Stands in for Ollama on the multi-agent path. It tells the agents apart by their system prompts: the orchestrator
/// plans, the retriever and the data agent call their tool once, the answer prompt answers, and the verifier supports
/// every statement. Each reply reports token counts, as Ollama does.
/// </summary>
internal sealed class AgentFakeModel : IAsyncDisposable
{
    private readonly WebApplication _server = WebApplication.CreateSlimBuilder().Build();

    private AgentFakeModel(string plan, string answer)
    {
        _server.Urls.Add("http://127.0.0.1:0");
        _server.MapPost("/api/chat", async (JsonElement request, HttpContext context) =>
        {
            var agent = Agent(request);
            Requests.Enqueue((agent, request.Clone()));
            if (agent == "data" && BlockData)
            {
                // Holds the data agent until the API gives up on the call, as if the API had stopped.
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }

            var messages = request.GetProperty("messages").EnumerateArray().ToList();
            var afterTool = messages[^1].GetProperty("role").GetString() == "tool";

            // The single agent's prompt starts like the answer prompt, but offers tools.
            var offersTools = request.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0;
            object message = agent switch
            {
                "orchestrator" => Text(plan),
                "retriever" when !afterTool => Call("search_documents", new() { ["query"] = "annual leave" }),
                "data" when !afterTool => Call("list_tickets", new() { ["customer_name"] = "Anna Cole" }),
                "retriever" or "data" => Text("done"),
                "answer" when offersTools && !afterTool => Call("search_documents", new() { ["query"] = "annual leave" }),
                "verifier" => Text(Verdicts(messages[^1].GetProperty("content").GetString()!)),
                "quotes" => Text("""{"quotes":[]}"""),
                _ => Text(answer),
            };
            return Results.Text(JsonSerializer.Serialize(new { model = "test", message, done = true, prompt_eval_count = 100, eval_count = 20 }) + "\n");
        });
    }

    public string Endpoint => _server.Urls.Single();

    /// <summary>Every request, with the agent that made it.</summary>
    public ConcurrentQueue<(string Agent, JsonElement Request)> Requests { get; } = [];

    /// <summary>While true, the data agent's calls never return.</summary>
    public bool BlockData { get; set; }

    public static async Task<AgentFakeModel> StartAsync(string plan, string answer = "You get 25 days.")
    {
        var model = new AgentFakeModel(plan, answer);
        await model._server.StartAsync(TestContext.Current.CancellationToken);
        return model;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private static string Agent(JsonElement request)
    {
        var messages = request.GetProperty("messages").EnumerateArray().ToList();
        var system = messages.FirstOrDefault(message => message.GetProperty("role").GetString() == "system");
        var text = system.ValueKind is JsonValueKind.Object ? system.GetProperty("content").GetString()! : "";
        return text switch
        {
            _ when text.Contains("You are the orchestrator", StringComparison.Ordinal) => "orchestrator",
            _ when text.Contains("You search Ostlemere Cycle Hire's documents", StringComparison.Ordinal) => "retriever",
            _ when text.Contains("You look up customers", StringComparison.Ordinal) => "data",
            _ when text.Contains("You check an answer", StringComparison.Ordinal) => "verifier",
            "" => "quotes",
            _ => "answer",
        };
    }

    private static string Verdicts(string request)
    {
        using var input = JsonDocument.Parse(request);
        var count = input.RootElement.GetProperty("statements").GetArrayLength();
        return JsonSerializer.Serialize(new { verdicts = Enumerable.Range(1, count).Select(statement => new { statement, verdict = "supported" }) });
    }

    private static object Text(string content) => new { role = "assistant", content };

    private static object Call(string name, Dictionary<string, object?> arguments) =>
        new { role = "assistant", content = "", tool_calls = new[] { new { function = new { name, arguments } } } };
}
