using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace AgenticAi.Infrastructure.Models;

/// <summary>
/// Adds the tool name to each tool result sent to Ollama. OllamaSharp 5.5.2 leaves it out, and without it gemma4:26b
/// returned an empty reply to about a quarter of data questions. Remove this once OllamaSharp sets the name itself
/// (https://github.com/awaescher/OllamaSharp/pull/405), as tracked in
/// https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/6.
/// </summary>
internal sealed class OllamaToolNameHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request is { Method.Method: "POST", Content: not null } && request.RequestUri?.AbsolutePath.EndsWith("/api/chat", StringComparison.Ordinal) == true)
        {
            // Reading buffers the content, so it can still be sent unchanged.
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            if (AddToolNames(body))
            {
                var mediaType = request.Content.Headers.ContentType ?? new MediaTypeHeaderValue("application/json");
                request.Content = new StringContent(body!.ToJsonString(), mediaType);
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }

    /// <summary>Names each tool message after the call it answers. Results follow their calls in the same order.</summary>
    internal static bool AddToolNames(JsonNode? body)
    {
        if (body?["messages"] is not JsonArray messages)
        {
            return false;
        }

        var changed = false;
        var calls = new Queue<string>();
        foreach (var message in messages.OfType<JsonObject>())
        {
            switch (message["role"]?.GetValue<string>())
            {
                case "assistant":
                    calls.Clear();
                    foreach (var call in message["tool_calls"] as JsonArray ?? [])
                    {
                        calls.Enqueue(call?["function"]?["name"]?.GetValue<string>() ?? "");
                    }

                    break;

                case "tool" when calls.TryDequeue(out var name):
                    if (message["tool_name"] is null && name.Length > 0)
                    {
                        message["tool_name"] = name;
                        changed = true;
                    }

                    break;
            }
        }

        return changed;
    }
}
