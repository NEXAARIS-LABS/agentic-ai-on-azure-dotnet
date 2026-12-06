using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Citations;
using AgenticAi.Application.Memory;
using AgenticAi.Application.Safety;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using AgenticAi.Identity;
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
    /// <summary>Maps the chat endpoints. Each needs a chat role and counts towards the user's rate limit.</summary>
    public static void MapChat(this IEndpointRouteBuilder routes)
    {
        var chat = routes.MapGroup("/chat").RequireAuthorization(ChatUsers.Policy).RequireRateLimiting(UsageLimits.Policy);
        chat.MapPost("", ReplyAsync);
        chat.MapPost("/runs/{runId}/resume", ResumeAsync);
        chat.MapPost("/summary", SummariseAsync);
    }

    /// <summary>
    /// Streams the reply as server-sent events: "session" first, then the parts as they happen. On the multi-agent path
    /// these are "run", "step", "tool", "notice", the text, "retry" if the answer is written again, "verdict" and
    /// "usage". "checking" and "citations" come last. The turn is saved to the user's conversation memory at the end, and
    /// the tokens used are added to their daily count.
    /// </summary>
    private static async Task<Results<ServerSentEventsResult<string>, ProblemHttpResult>> ReplyAsync(
        ChatRequest request,
        ClaimsPrincipal principal,
        IOptions<AuthOptions> auth,
        IOptions<UsageLimits> limits,
        IUsageLedger ledger,
        IContentGuard guard,
        ChatUseCase single,
        VerifiedChatUseCase verified,
        AgentChatUseCase agents,
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        IOptions<ChatModeOptions> mode,
        CancellationToken cancellationToken)
    {
        var user = ChatUsers.From(principal, auth.Value.AllowApplicationCallers)!;
        if (request.SessionId is { } given && !SessionId().IsMatch(given))
        {
            return TypedResults.Problem("The session id is not valid.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (await BudgetSpentAsync(user, limits.Value, ledger, cancellationToken) is { } spent)
        {
            return spent;
        }

        var sessionId = request.SessionId ?? Guid.NewGuid().ToString("N");
        var history = request.SessionId is null ? [] : await memory.LoadAsync(user.Id, sessionId, cancellationToken);
        if (!Conversation.TryCreate([.. history, new(Speaker.User, request.Message)], out var conversation, out var error))
        {
            return TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
        }

        // A question the guard judges to be an attack never reaches a model, and isn't kept in the conversation.
        var input = await guard.CheckSafelyAsync(GuardTarget.UserInput, request.Message, cancellationToken);
        if (input.IsBlocked)
        {
            return TypedResults.ServerSentEvents(BlockedEvents(sessionId, input));
        }

        var reply = mode.Value.Mode switch
        {
            ChatMode.MultiAgent => await agents.ReplyAsync(user, sessionId, conversation, cancellationToken),
            ChatMode.SingleAgentVerified => await verified.ReplyAsync(user, conversation, cancellationToken),
            _ => await single.ReplyAsync(user, conversation, cancellationToken),
        };
        return TypedResults.ServerSentEvents(
            ToEvents(citations, memory, runs, ledger, guard, user, reply, sessionId, request.Message, cancellationToken));
    }

    private static async IAsyncEnumerable<SseItem<string>> BlockedEvents(string sessionId, GuardVerdict verdict)
    {
        yield return Event("session", new { sessionId });
        yield return new SseItem<string>(NoticeFor(verdict, NoticePart.InputBlocked), "notice");
        yield return new SseItem<string>(GuardReply.Refusal);
        yield return Event("citations", Array.Empty<object>());
        await Task.CompletedTask;
    }

    private static string NoticeFor(GuardVerdict verdict, string blocked) =>
        verdict == GuardVerdict.Unavailable ? NoticePart.GuardUnavailable : blocked;

    /// <summary>
    /// Continues one of the user's multi-agent runs that stopped, from its latest checkpoint. Another user's run is not
    /// found. The events are as for /chat.
    /// </summary>
    private static async Task<Results<ServerSentEventsResult<string>, ProblemHttpResult>> ResumeAsync(
        string runId,
        ClaimsPrincipal principal,
        IOptions<AuthOptions> auth,
        IOptions<UsageLimits> limits,
        IUsageLedger ledger,
        IContentGuard guard,
        AgentChatUseCase agents,
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        CancellationToken cancellationToken)
    {
        var user = ChatUsers.From(principal, auth.Value.AllowApplicationCallers)!;
        if (!SessionId().IsMatch(runId))
        {
            return TypedResults.Problem("There is no run to resume with that id.", statusCode: StatusCodes.Status404NotFound);
        }

        if (await BudgetSpentAsync(user, limits.Value, ledger, cancellationToken) is { } spent)
        {
            return spent;
        }

        var outcome = await agents.ResumeAsync(runId, user, cancellationToken);
        return outcome.Status switch
        {
            ResumeStatus.Resumed => TypedResults.ServerSentEvents(
                ToEvents(citations, memory, runs, ledger, guard, user, outcome.Reply!, null, null, cancellationToken)),
            ResumeStatus.Running => TypedResults.Problem("The run is still going, so it can't be resumed yet.", statusCode: StatusCodes.Status409Conflict),
            _ => TypedResults.Problem("There is no run to resume with that id.", statusCode: StatusCodes.Status404NotFound),
        };
    }

    // A question that would start once the day's tokens are spent is refused. One already going is allowed to finish.
    private static async Task<ProblemHttpResult?> BudgetSpentAsync(
        ChatUser user, UsageLimits limits, IUsageLedger ledger, CancellationToken cancellationToken) =>
        await ledger.TokensUsedTodayAsync(user.Id, cancellationToken) >= limits.DailyTokens
            ? TypedResults.Problem("Today's token budget is spent. It resets at midnight UTC.", statusCode: StatusCodes.Status429TooManyRequests)
            : null;

    private static async IAsyncEnumerable<SseItem<string>> ToEvents(
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        IUsageLedger ledger,
        IContentGuard guard,
        ChatUser user,
        ChatReply reply,
        string? sessionId,
        string? question,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var item in StreamAsync(citations, memory, runs, guard, user, reply, sessionId, question, cancellationToken))
            {
                yield return item;
            }
        }
        finally
        {
            // Counted however the reply ends, so stopping a reply early doesn't avoid the budget.
            await ledger.AddTokensAsync(user.Id, reply.TokensUsed, CancellationToken.None);
        }
    }

    private static async IAsyncEnumerable<SseItem<string>> StreamAsync(
        CitationUseCase citations,
        IConversationMemory memory,
        IRunStore runs,
        IContentGuard guard,
        ChatUser user,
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
                case WithheldPart withheld:
                    yield return Event("withheld", withheld);
                    break;
            }
        }

        // The answer is checked once it is complete, because holding it back would end streaming. If the guard blocks
        // it, the page replaces it with the refusal, it isn't kept in the conversation, and it has no citations.
        if (answer.Length > 0)
        {
            var output = await guard.CheckSafelyAsync(GuardTarget.ModelOutput, answer.ToString(), cancellationToken);
            if (output.IsBlocked)
            {
                yield return new SseItem<string>(NoticeFor(output, NoticePart.OutputWithdrawn), "withdrawn");
                if (reply.RunId is { } withdrawnRun && reply.IsComplete)
                {
                    await runs.DeleteRunAsync(withdrawnRun, CancellationToken.None);
                }

                yield return Event("citations", Array.Empty<object>());
                yield break;
            }
        }

        yield return new SseItem<string>("", "checking");
        var statements = await citations.CheckAsync(reply, answer.ToString(), cancellationToken);

        // Saved before the last event, which the page takes as the end of the reply. Not cancelled with the request,
        // so a page that closes as the reply ends doesn't lose the turn or leave a completed run resumable.
        if ((sessionId ?? reply.SessionId) is { } session && (question ?? reply.Question) is { } asked && answer.Length > 0)
        {
            await memory.AppendAsync(user.Id, session, asked, answer.ToString(), CancellationToken.None);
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

    // The summary isn't added to the daily count, because its model call isn't metered. It is still refused once the
    // budget is spent, and it counts towards the rate limit.
    private static async Task<Results<Ok<ConversationSummary>, ProblemHttpResult>> SummariseAsync(
        SummaryRequest request,
        ClaimsPrincipal principal,
        IOptions<AuthOptions> auth,
        IOptions<UsageLimits> limits,
        IUsageLedger ledger,
        SummaryUseCase summary,
        CancellationToken cancellationToken)
    {
        var user = ChatUsers.From(principal, auth.Value.AllowApplicationCallers)!;
        if (await BudgetSpentAsync(user, limits.Value, ledger, cancellationToken) is { } spent)
        {
            return spent;
        }

        return Conversation.TryCreate(request.Messages, out var conversation, out var error, awaitingReply: false)
            ? TypedResults.Ok(await summary.SummariseAsync(conversation, cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
    }

    // A session or run id is 32 hexadecimal digits, as Guid.ToString("N") writes it.
    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex SessionId();
}
