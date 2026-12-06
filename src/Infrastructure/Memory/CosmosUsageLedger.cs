using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using AgenticAi.Application.Memory;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Memory;

/// <summary>
/// One item per user per day, partitioned by user, holding the tokens used that day. Tokens are added with a patch, so
/// replies ending at once on different instances don't lose each other's counts. Items expire after two days.
/// </summary>
internal sealed class CosmosUsageLedger(CosmosClient cosmos, IOptions<MemoryOptions> options, TimeProvider time) : IUsageLedger
{
    private static readonly int Lifetime = (int)TimeSpan.FromDays(2).TotalSeconds;

    private Container Container => cosmos.GetContainer(options.Value.Database, options.Value.Usage);

    public async Task<long> TokensUsedTodayAsync(string userId, CancellationToken cancellationToken)
    {
        try
        {
            var day = await Container.ReadItemAsync<Day>(Today(), new PartitionKey(userId), cancellationToken: cancellationToken);
            return day.Resource.Tokens;
        }
        catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound)
        {
            return 0;
        }
    }

    public async Task AddTokensAsync(string userId, long tokens, CancellationToken cancellationToken)
    {
        if (tokens <= 0)
        {
            return;
        }

        var id = Today();
        var partition = new PartitionKey(userId);
        while (true)
        {
            try
            {
                await Container.PatchItemAsync<Day>(id, partition, [PatchOperation.Increment("/tokens", tokens)], cancellationToken: cancellationToken);
                return;
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound)
            {
                try
                {
                    await Container.CreateItemAsync(new Day(id, userId, tokens, Lifetime), partition, cancellationToken: cancellationToken);
                    return;
                }
                catch (CosmosException created) when (created.StatusCode is HttpStatusCode.Conflict)
                {
                    // Another reply created the day first, so add to it.
                }
            }
        }
    }

    private string Today() => time.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <param name="Ttl">Seconds until Cosmos DB deletes the item.</param>
    internal sealed record Day([property: JsonPropertyName("id")] string Id, string UserId, long Tokens, int Ttl);
}
