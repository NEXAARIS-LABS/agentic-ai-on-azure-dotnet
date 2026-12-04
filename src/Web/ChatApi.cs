using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;

namespace AgenticAi.Web;

/// <summary>A passage from a document that a reply can cite by number.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

internal sealed record ChatMessage(string Speaker, string Text, IReadOnlyList<Citation> Sources);

internal sealed class ChatApi(HttpClient http)
{
    /// <summary>Streams the reply: one "sources" event, then the text.</summary>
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
