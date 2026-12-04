using System.Runtime.CompilerServices;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

public sealed class ChatUseCase(IChatClient client, IOptions<ModelOptions> options)
{
    /// <summary>Streams the reply to a conversation, a piece of text at a time.</summary>
    public async IAsyncEnumerable<string> StreamReplyAsync(
        Conversation conversation,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = options.Value;
        var chatOptions = new ChatOptions
        {
            ModelId = model.Name,
            Temperature = model.Temperature,
            TopP = model.TopP,
            MaxOutputTokens = model.MaxOutputTokens,
        };

        List<ChatMessage> messages =
        [
            new(ChatRole.System, SystemPrompt.Chat),
            .. conversation.Messages.Select(message => new ChatMessage(
                message.Speaker is Speaker.User ? ChatRole.User : ChatRole.Assistant, message.Text)),
        ];

        await foreach (var update in client.GetStreamingResponseAsync(messages, chatOptions, cancellationToken))
        {
            if (update.Text.Length > 0)
            {
                yield return update.Text;
            }
        }
    }
}
