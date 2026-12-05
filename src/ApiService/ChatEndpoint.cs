using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgenticAi.Application;
using AgenticAi.Application.Citations;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AgenticAi.ApiService;

internal sealed record ChatRequest(IReadOnlyList<Message> Messages);

internal static class ChatEndpoint
{
    public static void MapChat(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/chat", ReplyAsync);
        routes.MapPost("/chat/summary", SummariseAsync);
    }

    /// <summary>
    /// Streams the reply as server-sent events: a "tool" event for each tool call and a "notice" if the data is
    /// unavailable, the text, then "checking" and "citations".
    /// </summary>
    private static async Task<Results<ServerSentEventsResult<string>, ProblemHttpResult>> ReplyAsync(
        ChatRequest request, ChatUseCase chat, CitationUseCase citations, CancellationToken cancellationToken) =>
        Conversation.TryCreate(request.Messages, out var conversation, out var error)
            ? TypedResults.ServerSentEvents(ToEvents(citations, await chat.ReplyAsync(conversation, cancellationToken), cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);

    private static async IAsyncEnumerable<SseItem<string>> ToEvents(
        CitationUseCase citations, ChatReply reply, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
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
                    yield return new SseItem<string>(JsonSerializer.Serialize(tool.Call, JsonSerializerOptions.Web), "tool");
                    break;
                case NoticePart notice:
                    yield return new SseItem<string>(notice.Notice, "notice");
                    break;
            }
        }

        yield return new SseItem<string>("", "checking");
        var statements = await citations.CheckAsync(reply, answer.ToString(), cancellationToken);
        yield return new SseItem<string>(JsonSerializer.Serialize(statements, JsonSerializerOptions.Web), "citations");
    }

    private static async Task<Results<Ok<ConversationSummary>, ProblemHttpResult>> SummariseAsync(
        ChatRequest request, SummaryUseCase summary, CancellationToken cancellationToken) =>
        Conversation.TryCreate(request.Messages, out var conversation, out var error, awaitingReply: false)
            ? TypedResults.Ok(await summary.SummariseAsync(conversation, cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
}
