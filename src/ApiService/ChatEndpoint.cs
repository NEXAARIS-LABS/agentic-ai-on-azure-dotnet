using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Citations;
using AgenticAi.Application.Memory;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace AgenticAi.ApiService;

/// <param name="Message">The user's message.</param>
/// <param name="SessionId">The conversation to continue, as the "session" event gave it. Null to start a new one.</param>
internal sealed record ChatRequest(string Message, string? SessionId = null);

/// <summary>A conversation to summarise. The summary doesn't use the conversation memory.</summary>
internal sealed record SummaryRequest(IReadOnlyList<Message> Messages);

internal static partial class ChatEndpoint
{
    // Until sign-in arrives, every caller is the same local user. The stores already keep each user's data apart.
    private const string LocalUser = "local";

    public static void MapChat(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/chat", ReplyAsync);
        routes.MapPost("/chat/runs/{runId}/resume", ResumeAsync);
        routes.MapPost("/chat/summary", SummariseAsync);
    }

    /// <summary>
    /// Streams the reply as server-sent events: "session" first, then the parts as they happen. On the multi-agent path
    /// these are "run", "step", "tool", "notice", the text, "retry" if the answer is written again, "verdict" and
    /// "usage". "checking" and "citations" come last. The turn is saved to the conversation memory at the end.
    /// </summary>
    private static async Task<Results<ServerSentEventsResult<string>, ProblemHttpResult>> ReplyAsync(
        ChatRequest request,
        ChatUseCase single,
        VerifiedChatUseCase verified,
        AgentChatUseCase agents,
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        IOptions<ChatModeOptions> mode,
        CancellationToken cancellationToken)
    {
        if (request.SessionId is { } given && !SessionId().IsMatch(given))
        {
            return TypedResults.Problem("The session id is not valid.", statusCode: StatusCodes.Status400BadRequest);
        }

        var sessionId = request.SessionId ?? Guid.NewGuid().ToString("N");
        var history = request.SessionId is null ? [] : await memory.LoadAsync(LocalUser, sessionId, cancellationToken);
        if (!Conversation.TryCreate([.. history, new(Speaker.User, request.Message)], out var conversation, out var error))
        {
            return TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
        }

        var reply = mode.Value.Mode switch
        {
            ChatMode.MultiAgent => await agents.ReplyAsync(LocalUser, sessionId, conversation, cancellationToken),
            ChatMode.SingleAgentVerified => await verified.ReplyAsync(conversation, cancellationToken),
            _ => await single.ReplyAsync(conversation, cancellationToken),
        };
        return TypedResults.ServerSentEvents(ToEvents(citations, memory, runs, reply, sessionId, request.Message, cancellationToken));
    }

    /// <summary>Continues a multi-agent run that stopped, from its latest checkpoint. The events are as for /chat.</summary>
    private static async Task<Results<ServerSentEventsResult<string>, ProblemHttpResult>> ResumeAsync(
        string runId,
        AgentChatUseCase agents,
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        CancellationToken cancellationToken)
    {
        if (!SessionId().IsMatch(runId))
        {
            return TypedResults.Problem("There is no run to resume with that id.", statusCode: StatusCodes.Status404NotFound);
        }

        var outcome = await agents.ResumeAsync(runId, LocalUser, cancellationToken);
        return outcome.Status switch
        {
            ResumeStatus.Resumed => TypedResults.ServerSentEvents(ToEvents(citations, memory, runs, outcome.Reply!, null, null, cancellationToken)),
            ResumeStatus.Running => TypedResults.Problem("The run is still going, so it can't be resumed yet.", statusCode: StatusCodes.Status409Conflict),
            _ => TypedResults.Problem("There is no run to resume with that id.", statusCode: StatusCodes.Status404NotFound),
        };
    }

    private static async IAsyncEnumerable<SseItem<string>> ToEvents(
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        ChatReply reply,
        string? sessionId,
        string? question,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A resumed run learns its session from its checkpoint, so it sends no "session" event.
        if (sessionId is not null)
        {
            yield return Event("session", new { sessionId });
        }

        var answer = new StringBuilder();
        await foreach (var part in reply.Parts.WithCancellation(cancellationToken))
        {
            switch (part)
            {
                case TextPart text:
                    answer.Append(text.Text);
                    yield return new SseItem<string>(text.Text);
                    break;
                case ToolPart tool:
                    yield return Event("tool", tool.Call);
                    break;
                case NoticePart notice:
                    yield return new SseItem<string>(notice.Notice, "notice");
                    break;
                case RunPart run:
                    yield return Event("run", new { runId = run.RunId });
                    break;
                case StepPart step:
                    yield return Event("step", step.Step);
                    break;
                case RetryPart retry:
                    // The verifier rejected the answer, so the page clears it before the second one arrives.
                    answer.Clear();
                    yield return Event("retry", retry.Verdicts);
                    break;
                case VerdictPart verdict:
                    yield return Event("verdict", verdict.Verdict);
                    break;
                case UsagePart usage:
                    yield return Event("usage", usage.Usage);
                    break;
            }
        }

        yield return new SseItem<string>("", "checking");
        var statements = await citations.CheckAsync(reply, answer.ToString(), cancellationToken);

        // Saved before the last event, which the page takes as the end of the reply. Not cancelled with the request,
        // so a page that closes as the reply ends doesn't lose the turn or leave a completed run resumable.
        if ((sessionId ?? reply.SessionId) is { } session && (question ?? reply.Question) is { } asked && answer.Length > 0)
        {
            await memory.AppendAsync(LocalUser, session, asked, answer.ToString(), CancellationToken.None);
        }

        if (reply.RunId is { } runId && reply.IsComplete)
        {
            await runs.DeleteRunAsync(runId, CancellationToken.None);
        }

        yield return Event("citations", statements);
    }

    private static SseItem<string> Event<T>(string type, T data) => new(JsonSerializer.Serialize(data, Json), type);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private static async Task<Results<Ok<ConversationSummary>, ProblemHttpResult>> SummariseAsync(
        SummaryRequest request, SummaryUseCase summary, CancellationToken cancellationToken) =>
        Conversation.TryCreate(request.Messages, out var conversation, out var error, awaitingReply: false)
            ? TypedResults.Ok(await summary.SummariseAsync(conversation, cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);

    // A session or run id is 32 hexadecimal digits, as Guid.ToString("N") writes it.
    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex SessionId();
}
