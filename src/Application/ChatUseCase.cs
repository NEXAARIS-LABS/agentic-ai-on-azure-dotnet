using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

/// <summary>A source that the reply can cite: a passage from a document, or the rows a data tool returned.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

/// <summary>
/// The single agent, the stage 3 baseline: one model with every tool. Answers questions with document search, and the
/// data tools when they are available.
/// </summary>
/// <param name="client">The model, without function calling. Each reply adds its own, so its model calls can be counted.</param>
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

    /// <summary>The single agent's name in the usage.</summary>
    internal const string Agent = "chat";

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
        AITool[] tools =
        [
            DocumentSearchTool.Create(toolDescriptions, search, options.Value, reply),
            .. (data ?? []).Select(tool => new RecordedTool(tool, reply)),
        ];

        var messages = CreateMessages(prompt, conversation);

        // Counted like the agents' calls, so that the two paths can be compared. The quote check isn't counted on either.
        var usage = new RunUsage([]);
        var invoker = new FunctionInvokingChatClient(new UsageMeterChatClient(client, Agent, usage))
        {
            MaximumIterationsPerRequest = options.Value.MaxToolRounds,
        };
        reply.Parts = GenerateAsync(invoker, prompt, messages, tools, reply, usage, cancellationToken);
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
        FunctionInvokingChatClient invoker,
        Prompt prompt,
        List<ChatMessage> messages,
        AITool[] tools,
        ChatReply reply,
        RunUsage usage,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var step = KnowledgeTelemetry.Start("generate");
        var chatOptions = prompt.CreateOptions(options.Value);
        chatOptions.Tools = tools;

        // The tools run inside the stream, and each call is passed on as soon as it has finished.
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in invoker.GetStreamingResponseAsync(messages, chatOptions, cancellationToken))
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
        yield return new UsagePart(usage.Snapshot());

        // The quote check goes on with the same conversation, including the tool calls and their results.
        reply.Messages =
        [
            .. messages,
            .. updates.ToChatResponse().Messages.Where(message =>
                message.Contents.Any(content => content is FunctionCallContent or FunctionResultContent)),
        ];
    }
}
