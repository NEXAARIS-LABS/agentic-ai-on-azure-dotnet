using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgenticAi.Web;

/// <summary>A passage from a document that a reply can cite.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

/// <summary>Part of a reply, and whether a quote from a source supports it. Support is a name, such as "QuoteVerified".</summary>
public sealed record Statement(string Text, string Support, int? Source, string? Quote);

/// <summary>A tool the model called. RowCount is null if the call failed.</summary>
public sealed record ToolCall(
    string Name, IReadOnlyDictionary<string, JsonElement> Arguments, int? RowCount, IReadOnlyList<Citation> Sources);

internal sealed record ChatMessage(
    string Speaker,
    string Text,
    IReadOnlyList<Citation> Sources,
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<ToolCall> Tools,
    bool IsDataUnavailable);

internal sealed class ChatApi(HttpClient http)
{
    /// <summary>Streams the reply as events: "tool" and "notice" as they happen, the text, "checking", then "citations".</summary>
    public async IAsyncEnumerable<SseItem<string>> StreamReplyAsync(
        IEnumerable<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/chat")
        {
            Content = JsonContent.Create(new { messages = messages.Select(message => new { message.Speaker, message.Text }) }),
        };
        using var response = await http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancellationToken))
        {
            yield return item;
        }
    }
}
