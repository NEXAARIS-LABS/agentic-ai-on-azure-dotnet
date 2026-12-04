using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace AgenticAi.UnitTests;

/// <summary>Runs one scripted reply per call, and records what it was asked.</summary>
internal sealed class FakeChatClient(params Func<CancellationToken, IAsyncEnumerable<string>>[] replies) : IChatClient
{
    public int Calls { get; private set; }

    public IReadOnlyList<ChatMessage> Messages { get; private set; } = [];

    public ChatOptions? Options { get; private set; }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Messages = [.. messages];
        Options = options;

        await foreach (var text in replies[Calls++](cancellationToken))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public static IAsyncEnumerable<string> Reply(params string[] text) => text.ToAsyncEnumerable();

    public void Dispose()
    {
    }
}
