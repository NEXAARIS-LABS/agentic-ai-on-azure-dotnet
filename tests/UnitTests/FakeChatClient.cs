using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace AgenticAi.UnitTests;

/// <summary>Runs one scripted reply per call, and records what it was asked.</summary>
internal sealed class FakeChatClient : IChatClient
{
    private readonly Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>[] _replies;

    public FakeChatClient(params Func<CancellationToken, IAsyncEnumerable<string>>[] replies)
    {
        _replies = [.. replies.Select(reply => (Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>)(
            cancellationToken => reply(cancellationToken).Select(text => new ChatResponseUpdate(ChatRole.Assistant, text))))];
    }

    private FakeChatClient(Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>[] replies)
    {
        _replies = replies;
    }

    public int Calls { get; private set; }

    /// <summary>The messages of the last call.</summary>
    public IReadOnlyList<ChatMessage> Messages { get; private set; } = [];

    /// <summary>The options of the last call.</summary>
    public ChatOptions? Options { get; private set; }

    /// <summary>The options of every call, in order.</summary>
    public List<ChatOptions?> AllOptions { get; } = [];

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Messages = [.. messages];
        Options = options;
        AllOptions.Add(options?.Clone());

        await foreach (var update in _replies[Calls++](cancellationToken))
        {
            yield return update;
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    /// <summary>Replies that can also ask for tool calls.</summary>
    public static FakeChatClient WithUpdates(params Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>[] replies) =>
        new(replies);

    public static IAsyncEnumerable<string> Reply(params string[] text) => text.ToAsyncEnumerable();

    /// <summary>A reply that asks to call a tool.</summary>
    public static IAsyncEnumerable<ChatResponseUpdate> CallTool(string name, Dictionary<string, object?>? arguments = null) =>
        new[] { new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent($"call-{name}", name, arguments)]) }
            .ToAsyncEnumerable();

    public static IAsyncEnumerable<ChatResponseUpdate> Answer(params string[] text) =>
        text.Select(part => new ChatResponseUpdate(ChatRole.Assistant, part)).ToAsyncEnumerable();

    public void Dispose()
    {
    }
}
