using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

/// <summary>A passage that the reply can cite.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

public sealed record ChatReply(IReadOnlyList<Citation> Sources, IAsyncEnumerable<string> Text)
{
    /// <summary>What was sent to the model, so that the conversation can go on.</summary>
    internal IReadOnlyList<ChatMessage> Messages { get; init; } = [];
}

/// <summary>Answers questions from the documents.</summary>
public sealed class ChatUseCase(
    IChatClient client, IPromptProvider prompts, IKnowledgeSearch search, IOptions<ModelOptions> options)
{
    /// <summary>Part of the sentence that prompts/chat.md asks for when the documents have no answer.</summary>
    internal const string Refusal = "This was not found in the documents";

    // Quotes are still escaped, so a passage can't break out of its JSON string.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Finds the sources, then streams the reply a piece of text at a time.</summary>
    public async Task<ChatReply> ReplyAsync(Conversation conversation, CancellationToken cancellationToken = default)
    {
        var question = conversation.Messages[^1].Text;
        var sources = await FindSourcesAsync(question, cancellationToken);
        var prompt = prompts.Render(PromptDefinition.Chat, new Dictionary<string, string>());
        var messages = CreateMessages(prompt, conversation, question, sources);
        return new ChatReply(sources, GenerateAsync(prompt, messages, sources.Count, cancellationToken)) { Messages = messages };
    }

    private async Task<IReadOnlyList<Citation>> FindSourcesAsync(string question, CancellationToken cancellationToken)
    {
        using var step = KnowledgeTelemetry.Start("retrieve");
        var found = await search.SearchAsync(question, cancellationToken);
        step?.SetTag(KnowledgeTelemetry.ChunkCount, found.Count);

        var kept = TokenBudget.TakeWhileFits(found, options.Value.MaxContextTokens, chunk => $"{chunk.Section}\n{chunk.Text}");
        return
        [
            .. kept.Select((chunk, index) =>
                new Citation(index + 1, chunk.Source, chunk.Section, chunk.Page, chunk.Text)),
        ];
    }

    private List<ChatMessage> CreateMessages(
        Prompt prompt, Conversation conversation, string question, IReadOnlyList<Citation> sources)
    {
        var history = TokenBudget.Trim(conversation.Messages, options.Value.MaxHistoryTokens, message => message.Text);
        return
        [
            new(ChatRole.System, prompt.Text),
            .. history.SkipLast(1).Select(message => new ChatMessage(
                message.Speaker is Speaker.User ? ChatRole.User : ChatRole.Assistant, message.Text)),
            new(ChatRole.User, JsonSerializer.Serialize(
                new
                {
                    documents = sources.Select(source => new { source.Number, source.Section, source.Text }),
                    question,
                },
                Json)),
        ];
    }

    private async IAsyncEnumerable<string> GenerateAsync(
        Prompt prompt,
        IReadOnlyList<ChatMessage> messages,
        int sourceCount,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var step = KnowledgeTelemetry.Start("generate");
        step?.SetTag(KnowledgeTelemetry.ChunkCount, sourceCount);

        await foreach (var update in client.GetStreamingResponseAsync(
            messages, prompt.CreateOptions(options.Value), cancellationToken))
        {
            if (update.Text.Length > 0)
            {
                yield return update.Text;
            }
        }
    }
}
