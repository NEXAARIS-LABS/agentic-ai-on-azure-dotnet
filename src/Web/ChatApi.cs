using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;

namespace AgenticAi.Web;

internal sealed record ChatMessage(string Speaker, string Text);

internal sealed class ChatApi(HttpClient http)
{
    public async IAsyncEnumerable<string> StreamReplyAsync(
        IEnumerable<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/chat")
        {
            Content = JsonContent.Create(new { messages }),
        };
        using var response = await http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancellationToken))
        {
            yield return item.Data;
        }
    }
}
