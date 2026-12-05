using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

/// <summary>A source that the reply can cite: a passage from a document, or the rows a data tool returned.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

/// <summary>Answers questions with the tools: document search, and the data tools when they are available.</summary>
public sealed class ChatUseCase(
    IChatClient client,
    IPromptProvider prompts,
    IToolDescriptions toolDescriptions,
    IKnowledgeSearch search,
    IDataTools dataTools,
    IOptions<ModelOptions> options)
{
    /// <summary>The start of the sentence that prompts/chat.md asks for when the tools have no answer.</summary>
    internal const string Refusal = "This was not found in the documents or the data";

    internal const string SearchTool = "search_documents";

    // Quotes are still escaped, so a passage can't break out of its JSON string.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Gets the tools, then streams the reply: the tool calls as they happen, and the answer.</summary>
    public async Task<ChatReply> ReplyAsync(Conversation conversation, CancellationToken cancellationToken = default)
    {
        var data = await dataTools.GetToolsAsync(cancellationToken);
        var reply = new ChatReply(isDataAvailable: data is not null);
        var prompt = prompts.Render(PromptDefinition.Chat, new Dictionary<string, string>());
        AITool[] tools = [CreateSearchTool(reply), .. (data ?? []).Select(tool => new RecordedTool(tool, reply))];

        var messages = CreateMessages(prompt, conversation);
        reply.Parts = GenerateAsync(prompt, messages, tools, reply, cancellationToken);
        return reply;
    }

    private List<ChatMessage> CreateMessages(Prompt prompt, Conversation conversation)
    {
        var history = TokenBudget.Trim(conversation.Messages, options.Value.MaxHistoryTokens, message => message.Text);
        return
        [
            new(ChatRole.System, prompt.Text),
            .. history.Select(message => new ChatMessage(
                message.Speaker is Speaker.User ? ChatRole.User : ChatRole.Assistant, message.Text)),
        ];
    }

    private async IAsyncEnumerable<ReplyPart> GenerateAsync(
        Prompt prompt,
        List<ChatMessage> messages,
        AITool[] tools,
        ChatReply reply,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var step = KnowledgeTelemetry.Start("generate");
        var chatOptions = prompt.CreateOptions(options.Value);
        chatOptions.Tools = tools;

        // The tools run inside the stream, and each call is passed on as soon as it has finished.
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(messages, chatOptions, cancellationToken))
        {
            updates.Add(update);
            foreach (var part in reply.TakeParts())
            {
                yield return part;
            }

            if (update.Text.Length > 0)
            {
                yield return new TextPart(update.Text);
            }
        }

        foreach (var part in reply.TakeParts())
        {
            yield return part;
        }

        step?.SetTag(KnowledgeTelemetry.ChunkCount, reply.Sources.Count);

        // The quote check goes on with the same conversation, including the tool calls and their results.
        reply.Messages =
        [
            .. messages,
            .. updates.ToChatResponse().Messages.Where(message =>
                message.Contents.Any(content => content is FunctionCallContent or FunctionResultContent)),
        ];
    }

    private AIFunction CreateSearchTool(ChatReply reply)
    {
        var description = toolDescriptions.Find(SearchTool);
        return AIFunctionFactory.Create(
            (string query, CancellationToken cancellationToken) => SearchAsync(query, reply, cancellationToken),
            new AIFunctionFactoryOptions
            {
                Name = description.Name,
                Description = description.Description,
                JsonSchemaCreateOptions = new AIJsonSchemaCreateOptions
                {
                    ParameterDescriptionProvider = parameter => description.Parameters.GetValueOrDefault(parameter.Name ?? ""),
                },
            });
    }

    private async Task<JsonElement> SearchAsync(string query, ChatReply reply, CancellationToken cancellationToken)
    {
        using var step = KnowledgeTelemetry.Start("retrieve");
        IReadOnlyList<FoundChunk> found;
        try
        {
            found = await search.SearchAsync(query, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The page and the evaluation still show that the model searched. The model is told the call failed.
            reply.Record(new ToolCall(SearchTool, new Dictionary<string, object?> { ["query"] = query }, null, []));
            throw;
        }

        step?.SetTag(KnowledgeTelemetry.ChunkCount, found.Count);

        var kept = TokenBudget.TakeWhileFits(found, options.Value.MaxContextTokens, chunk => $"{chunk.Section}\n{chunk.Text}");
        var sources = kept.Select(chunk => reply.AddSource(chunk.Source, chunk.Section, chunk.Page, chunk.Text)).ToList();
        reply.Record(new ToolCall(SearchTool, new Dictionary<string, object?> { ["query"] = query }, sources.Count, sources));

        return JsonSerializer.SerializeToElement(
            new { documents = sources.Select(source => new { source.Number, source.Section, source.Text }) }, Json);
    }
}
