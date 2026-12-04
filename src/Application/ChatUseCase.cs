using System.Globalization;
using System.Runtime.CompilerServices;
using AgenticAi.Application.Prompts;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

public sealed class ChatUseCase(
    IChatClient client, IPromptProvider prompts, IOptions<ModelOptions> options, TimeProvider time)
{
    /// <summary>Streams the reply to a conversation, a piece of text at a time.</summary>
    public async IAsyncEnumerable<string> StreamReplyAsync(
        Conversation conversation,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = options.Value;
        var today = time.GetLocalNow().ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var prompt = prompts.Render(PromptDefinition.Chat, new Dictionary<string, string> { ["today"] = today });

        List<ChatMessage> messages =
        [
            new(ChatRole.System, prompt.Text),
            .. TokenBudget.Trim(conversation.Messages, model.MaxHistoryTokens, message => message.Text)
                .Select(message => new ChatMessage(
                    message.Speaker is Speaker.User ? ChatRole.User : ChatRole.Assistant, message.Text)),
        ];

        await foreach (var update in client.GetStreamingResponseAsync(
            messages, prompt.CreateOptions(model), cancellationToken))
        {
            if (update.Text.Length > 0)
            {
                yield return update.Text;
            }
        }
    }
}
