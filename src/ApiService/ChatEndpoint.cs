using AgenticAi.Application;
using AgenticAi.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AgenticAi.ApiService;

internal sealed record ChatRequest(IReadOnlyList<Message> Messages);

internal static class ChatEndpoint
{
    public static void MapChat(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/chat", Reply);
        routes.MapPost("/chat/summary", SummariseAsync);
    }

    /// <summary>Streams the reply as server-sent events.</summary>
    private static Results<ServerSentEventsResult<string>, ProblemHttpResult> Reply(
        ChatRequest request, ChatUseCase chat, CancellationToken cancellationToken) =>
        Conversation.TryCreate(request.Messages, out var conversation, out var error)
            ? TypedResults.ServerSentEvents(chat.StreamReplyAsync(conversation, cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);

    private static async Task<Results<Ok<ConversationSummary>, ProblemHttpResult>> SummariseAsync(
        ChatRequest request, SummaryUseCase summary, CancellationToken cancellationToken) =>
        Conversation.TryCreate(request.Messages, out var conversation, out var error, awaitingReply: false)
            ? TypedResults.Ok(await summary.SummariseAsync(conversation, cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
}
