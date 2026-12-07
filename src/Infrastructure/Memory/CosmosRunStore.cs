using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgenticAi.Application.Memory;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Memory;

/// <summary>
/// Saves Agent Framework checkpoints in Cosmos DB, one item per checkpoint, partitioned by run, with one more item
/// that names the run's owner. Written here rather than taken from Microsoft.Agents.AI.CosmosNoSql, which is only a
/// preview. See decision 19.
/// </summary>
internal sealed class CosmosRunStore(CosmosClient cosmos, IOptions<MemoryOptions> options, TimeProvider time) : JsonCheckpointStore, IRunStore
{
    internal const string OwnerId = "owner";

    private long _sequence;

    private Container Container => cosmos.GetContainer(options.Value.Database, options.Value.Checkpoints);

    public override async ValueTask<CheckpointInfo> CreateCheckpointAsync(string sessionId, JsonElement value, CheckpointInfo? parent = null)
    {
        var item = new Checkpoint(
            Guid.NewGuid().ToString("N"),
            sessionId,
            parent?.CheckpointId,
            NextSequence(),
            value,
            (int)options.Value.CheckpointLifetime.TotalSeconds);
        await Container.CreateItemAsync(item, new PartitionKey(sessionId));
        return new CheckpointInfo(sessionId, item.Id);
    }

    public override async ValueTask<JsonElement> RetrieveCheckpointAsync(string sessionId, CheckpointInfo key)
    {
        var item = await Container.ReadItemAsync<Checkpoint>(key.CheckpointId, new PartitionKey(sessionId));
        return item.Resource.State;
    }

    // The store's contract: oldest first, so that the last one is the latest. Only checkpoints have a sequence, so the
    // owner and the lease, which share the partition, are left out.
    public override async ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string sessionId, CheckpointInfo? withParent = null)
    {
        var query = withParent is null
            ? new QueryDefinition("SELECT c.id, c.sequence FROM c WHERE IS_DEFINED(c.sequence) ORDER BY c.sequence")
            : new QueryDefinition("SELECT c.id, c.sequence FROM c WHERE c.parent = @parent ORDER BY c.sequence")
                .WithParameter("@parent", withParent.CheckpointId);
        var ids = await ReadAsync<CheckpointId>(query, sessionId, CancellationToken.None);
        return [.. ids.Select(id => new CheckpointInfo(sessionId, id.Id))];
    }

    // It expires with the checkpoints, so a run that can no longer be resumed has no owner either.
    public async Task SaveOwnerAsync(string runId, string userId, CancellationToken cancellationToken) =>
        await Container.CreateItemAsync(
            new Owner(OwnerId, runId, userId, (int)options.Value.CheckpointLifetime.TotalSeconds),
            new PartitionKey(runId),
            cancellationToken: cancellationToken);

    public async Task<string?> FindOwnerAsync(string runId, CancellationToken cancellationToken)
    {
        try
        {
            var owner = await Container.ReadItemAsync<Owner>(OwnerId, new PartitionKey(runId), cancellationToken: cancellationToken);
            return owner.Resource.UserId;
        }
        catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // Everything in the run's partition: the checkpoints, the owner and any lease.
    public async Task DeleteRunAsync(string runId, CancellationToken cancellationToken)
    {
        var ids = await ReadAsync<CheckpointId>(new QueryDefinition("SELECT c.id FROM c"), runId, cancellationToken);
        foreach (var id in ids)
        {
            try
            {
                await Container.DeleteItemAsync<JsonElement>(id.Id, new PartitionKey(runId), cancellationToken: cancellationToken);
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound)
            {
                // A lease released, or an item expired, since the query.
            }
        }
    }

    // Milliseconds since 1970, then a counter, so that checkpoints made in the same millisecond keep their order.
    private long NextSequence()
    {
        var now = time.GetUtcNow().ToUnixTimeMilliseconds() * 1_000;
        long current, next;
        do
        {
            current = Interlocked.Read(ref _sequence);
            next = Math.Max(now, current + 1);
        }
        while (Interlocked.CompareExchange(ref _sequence, next, current) != current);
        return next;
    }

    private async Task<List<T>> ReadAsync<T>(QueryDefinition query, string runId, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        using var feed = Container.GetItemQueryIterator<T>(query, requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(runId) });
        while (feed.HasMoreResults)
        {
            items.AddRange(await feed.ReadNextAsync(cancellationToken));
        }

        return items;
    }

    /// <param name="Ttl">Seconds until Cosmos DB deletes the item, if the run never completes.</param>
    internal sealed record Checkpoint(
        [property: JsonPropertyName("id")] string Id,
        string RunId,
        string? Parent,
        long Sequence,
        JsonElement State,
        int Ttl);

    internal sealed record CheckpointId([property: JsonPropertyName("id")] string Id);

    /// <param name="Ttl">Seconds until Cosmos DB deletes the item, as for the checkpoints.</param>
    internal sealed record Owner([property: JsonPropertyName("id")] string Id, string RunId, string UserId, int Ttl);
}
