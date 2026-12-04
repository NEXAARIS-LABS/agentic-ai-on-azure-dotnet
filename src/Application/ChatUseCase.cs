using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

/// <summary>A passage the reply can cite. The reply refers to it by number, such as [1].</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

public sealed record ChatReply(IReadOnlyList<Citation> Sources, IAsyncEnumerable<string> Text);

/// <summary>Answers questions from the documents.</summary>
public sealed partial class ChatUseCase(
    IChatClient client, IPromptProvider prompts, IKnowledgeSearch search, IOptions<ModelOptions> options)
{
    // Quotes are still escaped, so a passage can't break out of its JSON string.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Finds the sources, then streams the reply a piece of text at a time.</summary>
    public async Task<ChatReply> ReplyAsync(Conversation conversation, CancellationToken cancellationToken = default)
    {
        var question = conversation.Messages[^1].Text;
        var sources = await FindSourcesAsync(question, cancellationToken);
        return new ChatReply(sources, GenerateAsync(conversation, question, sources, cancellationToken));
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

    private async IAsyncEnumerable<string> GenerateAsync(
        Conversation conversation,
        string question,
        IReadOnlyList<Citation> sources,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var step = KnowledgeTelemetry.Start("generate");
        step?.SetTag(KnowledgeTelemetry.ChunkCount, sources.Count);

        var model = options.Value;
        var prompt = prompts.Render(PromptDefinition.Chat, new Dictionary<string, string>());
        var history = TokenBudget.Trim(conversation.Messages, model.MaxHistoryTokens, message => message.Text);
        List<ChatMessage> messages =
        [
            new(ChatRole.System, prompt.Text),
            .. history.SkipLast(1).Select(message => message.Speaker is Speaker.User
                ? new ChatMessage(ChatRole.User, message.Text)

                // Numbers in an earlier reply refer to that reply's sources.
                : new ChatMessage(ChatRole.Assistant, CitationNumber().Replace(message.Text, ""))),
            new(ChatRole.User, JsonSerializer.Serialize(
                new
                {
                    documents = sources.Select(source => new { source.Number, source.Section, source.Text }),
                    question,
                },
                Json)),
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

    // Matches [1] and [1, 2].
    [GeneratedRegex(@"\s*\[\d+(?:,\s*\d+)*\]")]
    private static partial Regex CitationNumber();
}
