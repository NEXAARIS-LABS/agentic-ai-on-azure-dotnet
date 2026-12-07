using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

/// <summary>A source that the reply can cite: a passage from a document, or the rows a data tool returned.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

/// <summary>
/// The single agent, the stage 3 baseline: one model with every tool. Answers questions with document search, and the
/// data tools when they are available.
/// </summary>
/// <param name="client">The model, without function calling. Each reply adds its own, so its model calls can be counted.</param>
/// <param name="variants">The version 0.5.1 experiments: the lookup rule and the follow-up rewrite. Both are off without it.</param>
public sealed class ChatUseCase(
    IChatClient client,
    IPromptProvider prompts,
    IToolDescriptions toolDescriptions,
    IKnowledgeSearch search,
    IDataTools dataTools,
    IOptions<ModelOptions> options,
    IOptions<ChatModeOptions>? variants = null,
    ILogger<ChatUseCase>? logger = null,
    IAuditLog? audit = null,
    TimeProvider? time = null,
    IContentGuard? guard = null)
{
    /// <summary>The start of the sentence that prompts/chat.md asks for when the tools have no answer.</summary>
    internal const string Refusal = "This was not found in the documents or the data";

    /// <summary>The single agent's name in the usage.</summary>
    internal const string Agent = "chat";

    /// <summary>The name in the usage of the call that rewrites a follow-up question.</summary>
    internal const string Rewriter = "rewrite";

    private static readonly char[] LineBreaks = ['\n', '\r', '\u0085', '\u2028', '\u2029'];

    /// <summary>The name in the usage of the final call, which answers from the evidence when the reply had no text.</summary>
    internal const string FinalAnswer = "final-answer";

    // Quotes are still escaped, so a passage can't break out of its JSON string.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Gets the tools the user may use, then streams the reply: the tool calls as they happen, and the answer. A user who
    /// may not use the data tools is never offered them, and the MCP server isn't contacted.
    /// </summary>
    public Task<ChatReply> ReplyAsync(ChatUser user, Conversation conversation, CancellationToken cancellationToken = default) =>
        ReplyAsync(user, conversation, questionCheck: null, cancellationToken);

    /// <summary>
    /// As above, while the guard is still checking the question. The model starts at once, but the reply waits for the
    /// check at the model's first word or tool call, so nothing is shown and no tool runs before it has passed. A blocked
    /// question ends the reply with a <see cref="BlockedPart"/> and stops the model.
    /// </summary>
    public async Task<ChatReply> ReplyAsync(
        ChatUser user, Conversation conversation, Task<GuardVerdict>? questionCheck, CancellationToken cancellationToken)
    {
        var data = user.MayUseData ? await dataTools.GetToolsAsync(cancellationToken) : null;
        var reply = new ChatReply(isDataAvailable: data is not null, isDataPermitted: user.MayUseData);
        var context = new ToolContext(user, audit ?? NoAuditLog.Instance, time ?? TimeProvider.System, guard, questionCheck);
        var variant = variants?.Value ?? new ChatModeOptions();
        var prompt = prompts.Render(
            variant.LookupRule ? PromptDefinition.ChatWithLookupRule : PromptDefinition.Chat, new Dictionary<string, string>());
        AITool[] tools =
        [
            DocumentSearchTool.Create(toolDescriptions, search, options.Value, reply, context),
            .. (data ?? []).Select(tool => new RecordedTool(tool, reply, context)),
        ];

        var messages = CreateMessages(prompt, conversation);

        // Counted like the agents' calls, so that the two paths can be compared. The quote check isn't counted on either.
        var usage = new RunUsage([], reply);
        var invoker = new FunctionInvokingChatClient(new UsageMeterChatClient(client, Agent, usage))
        {
            MaximumIterationsPerRequest = options.Value.MaxToolRounds,
        };
        var rewrite = variant.RewriteFollowUps && conversation.Messages.Count > 1;
        reply.Parts = GenerateAsync(invoker, prompt, messages, tools, reply, usage, rewrite, conversation, questionCheck, cancellationToken);
        return reply;
    }

    /// <summary>
    /// Asks the model to rewrite the latest question so that it makes sense on its own, from the earlier turns sent as
    /// data. If the model fails or returns nothing usable, the question is kept as it was.
    /// </summary>
    private async Task<string> RewriteAsync(List<ChatMessage> messages, RunUsage usage, CancellationToken cancellationToken)
    {
        var question = messages[^1].Text;
        var prompt = prompts.Render(PromptDefinition.Rewrite, new Dictionary<string, string>());
        var input = JsonSerializer.Serialize(
            new
            {
                earlier_turns = messages.Skip(1).SkipLast(1).Select(message => new
                {
                    speaker = message.Role == ChatRole.User ? "user" : "assistant",
                    text = message.Text,
                }),
                latest_question = question,
            },
            Json);

        try
        {
            var response = await new UsageMeterChatClient(client, Rewriter, usage).GetResponseAsync(
                [new(ChatRole.System, prompt.Text), new(ChatRole.User, input)], prompt.CreateOptions(options.Value), cancellationToken);
            var rewritten = response.Text.Trim().Trim('"').Trim();

            // A rewrite cut off at the output limit, or on more than one line, isn't a question to trust.
            return response.FinishReason != ChatFinishReason.Length
                && rewritten.Length is > 0 and <= 500
                && rewritten.IndexOfAny(LineBreaks) < 0 ? rewritten : question;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return question;
        }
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
        bool rewrite,
        Conversation conversation,
        Task<GuardVerdict>? questionCheck,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Only when an earlier turn is still there after the history was trimmed, as otherwise there is nothing to resolve.
        if (rewrite && messages.Count > 2)
        {
            // The earlier turns stay in the conversation. Only the latest question is replaced.
            messages[^1] = new ChatMessage(ChatRole.User, await RewriteAsync(messages, usage, cancellationToken));
        }

        using var step = KnowledgeTelemetry.Start("generate");
        var chatOptions = prompt.CreateOptions(options.Value);
        chatOptions.Tools = tools;

        // The tools run inside the stream, and each call is passed on as soon as it has finished.
        var updates = new List<ChatResponseUpdate>();
        var answer = new StringBuilder();
        await foreach (var update in invoker.GetStreamingResponseAsync(messages, chatOptions, cancellationToken))
        {
            // A tool runs only after the model's whole first response has been read, so waiting here, at its first
            // update, keeps every tool and every word back until the question has passed. Leaving the loop stops the model.
            if (questionCheck is not null)
            {
                var question = await questionCheck;
                questionCheck = null;
                if (question.IsBlocked)
                {
                    yield return new BlockedPart(question);
                    yield break;
                }
            }

            updates.Add(update);
            foreach (var part in reply.TakeParts())
            {
                yield return part;
            }

            if (update.Text.Length > 0)
            {
                answer.Append(update.Text);
                yield return new TextPart(update.Text);
            }
        }

        // A model that sent nothing at all: the question is still checked before the answer from the evidence.
        if (questionCheck is not null && (await questionCheck).IsBlocked)
        {
            yield return new BlockedPart(await questionCheck);
            yield break;
        }

        foreach (var part in reply.TakeParts())
        {
            yield return part;
        }

        // The quote check goes on with the same conversation, including the tool calls and their results.
        reply.Messages =
        [
            .. messages,
            .. updates.ToChatResponse().Messages.Where(message =>
                message.Contents.Any(content => content is FunctionCallContent or FunctionResultContent)),
        ];

        if (EmptyReply.IsEmpty(answer.ToString()))
        {
            // At the tool-round limit the tools are taken away, but the local model can still ask for one more search, and
            // its reply then has no text. So one final call answers from the evidence, sent as data, with no tools at all.
            var history = conversation.Messages.Take(conversation.Messages.Count - 1).ToList();
            var start = RunState.Start(
                "", "", conversation.Messages[^1].Text,
                history.Count == 0 ? history : [.. TokenBudget.Trim(history, options.Value.MaxHistoryTokens, message => message.Text)],
                reply.IsDataAvailable,
                DateTimeOffset.MaxValue);
            var state = start with { Sources = reply.Sources };
            await foreach (var text in AgentTeam.AnswerFromEvidenceAsync(
                new UsageMeterChatClient(client, FinalAnswer, usage), FinalAnswer, prompts, options.Value, state, cancellationToken))
            {
                answer.Append(text);
                yield return new TextPart(text);
            }

            reply.Messages = AgentTeam.EvidenceMessages(state);
            if (EmptyReply.IsEmpty(answer.ToString()))
            {
                EmptyReply.Log(logger ?? (ILogger)NullLogger.Instance, "single agent");
                foreach (var part in EmptyReply.Parts)
                {
                    yield return part;
                }
            }
        }

        step?.SetTag(KnowledgeTelemetry.ChunkCount, reply.Sources.Count);
        yield return new UsagePart(usage.Snapshot());
    }
}
