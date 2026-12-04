using System.Diagnostics;
using AgenticAi.Application.Prompts;
using Microsoft.Extensions.AI;

namespace AgenticAi.Infrastructure.Prompts;

/// <summary>Adds the prompt's id and version to the trace of each model call.</summary>
internal sealed class PromptTelemetryChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        AddTags(options);
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        AddTags(options);
        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }

    private static void AddTags(ChatOptions? options)
    {
        foreach (var key in (string[])[Prompt.IdKey, Prompt.VersionKey])
        {
            if (options?.AdditionalProperties?.TryGetValue(key, out var value) is true)
            {
                Activity.Current?.SetTag(key, value);
            }
        }
    }
}
