using System.Text.Json.Serialization;
using AgenticAi.Application.Memory;
using AgenticAi.Domain;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Memory;

/// <summary>
/// One item per turn, partitioned by session, so a conversation is read from a single partition. Each item names the
/// user who asked, and only that user's turns are read back. Each item has a time-to-live, so a conversation is
/// forgotten a day after its latest turn.
/// </summary>
internal sealed class CosmosConversationMemory(CosmosClient cosmos, IOptions<MemoryOptions> options, TimeProvider time) : IConversationMemory
{
    private Container Container => cosmos.GetContainer(options.Value.Database, options.Value.Conversations);

    public async Task<IReadOnlyList<Message>> LoadAsync(string userId, string sessionId, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition("SELECT TOP @turns * FROM c WHERE c.userId = @user ORDER BY c.createdAt DESC")
            .WithParameter("@turns", options.Value.MaxTurns)
            .WithParameter("@user", userId);
        var turns = new List<Turn>();
        using var feed = Container.GetItemQueryIterator<Turn>(
            query, requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(sessionId) });
        while (feed.HasMoreResults)
        {
            turns.AddRange(await feed.ReadNextAsync(cancellationToken));
        }

        return [.. turns.OrderBy(turn => turn.CreatedAt).SelectMany(turn => new[]
        {
            new Message(Speaker.User, turn.Question),
            new Message(Speaker.Assistant, turn.Answer),
        })];
    }

    public async Task AppendAsync(string userId, string sessionId, string question, string answer, CancellationToken cancellationToken)
    {
        var turn = new Turn(
            Guid.NewGuid().ToString("N"),
            sessionId,
            userId,
            question,
            answer,
            time.GetUtcNow().ToUnixTimeMilliseconds(),
            (int)options.Value.ConversationLifetime.TotalSeconds);
        await Container.CreateItemAsync(turn, new PartitionKey(sessionId), cancellationToken: cancellationToken);
    }

    /// <param name="Ttl">Seconds until Cosmos DB deletes the item.</param>
    internal sealed record Turn(
        [property: JsonPropertyName("id")] string Id,
        string SessionId,
        string UserId,
        string Question,
        string Answer,
        long CreatedAt,
        int Ttl);
}
