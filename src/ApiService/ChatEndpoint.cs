using AgenticAi.Application;
using AgenticAi.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AgenticAi.ApiService;

internal sealed record ChatRequest(IReadOnlyList<Message> Messages);

internal static class ChatEndpoint
{
    /// <summary>Streams the reply as server-sent events.</summary>
    public static void MapChat(this IEndpointRouteBuilder routes) => routes.MapPost("/chat", Reply);

    private static Results<ServerSentEventsResult<string>, ProblemHttpResult> Reply(
        ChatRequest request, ChatUseCase chat, CancellationToken cancellationToken) =>
        Conversation.TryCreate(request.Messages, out var conversation, out var error)
            ? TypedResults.ServerSentEvents(chat.StreamReplyAsync(conversation, cancellationToken))
            : TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
}
