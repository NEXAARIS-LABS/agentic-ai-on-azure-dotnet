using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using AgenticAi.Application.Memory;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Memory;

/// <summary>
/// One item per user per minute, partitioned by user, holding the requests made in that minute. Each request adds one
/// with a patch, which returns the new total, so requests arriving at once on different instances are all counted.
/// Items expire after two minutes.
/// </summary>
internal sealed class CosmosRequestCounter(CosmosClient cosmos, IOptions<MemoryOptions> options, TimeProvider time) : IRequestCounter
{
    private static readonly int Lifetime = (int)TimeSpan.FromMinutes(2).TotalSeconds;

    private Container Container => cosmos.GetContainer(options.Value.Database, options.Value.Limits);

    public async Task<RequestCount> CountAsync(string userId, CancellationToken cancellationToken)
    {
        // The minute is fixed once, so the item counted and the end returned are the same minute.
        var now = time.GetUtcNow();
        var minute = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero);
        var ends = minute.AddMinutes(1);
        var id = minute.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        var partition = new PartitionKey(userId);
        while (true)
        {
            try
            {
                var patched = await Container.PatchItemAsync<Minute>(id, partition, [PatchOperation.Increment("/count", 1)], cancellationToken: cancellationToken);
                return new RequestCount(patched.Resource.Count, ends);
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound)
            {
                try
                {
                    await Container.CreateItemAsync(new Minute(id, userId, 1, Lifetime), partition, cancellationToken: cancellationToken);
                    return new RequestCount(1, ends);
                }
                catch (CosmosException created) when (created.StatusCode is HttpStatusCode.Conflict)
                {
                    // Another request created the minute first, so add to it.
                }
            }
        }
    }

    /// <param name="Ttl">Seconds until Cosmos DB deletes the item.</param>
    internal sealed record Minute([property: JsonPropertyName("id")] string Id, string UserId, long Count, int Ttl);
}
