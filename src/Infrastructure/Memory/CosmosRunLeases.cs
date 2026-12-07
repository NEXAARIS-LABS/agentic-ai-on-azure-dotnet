using System.Net;
using System.Text.Json.Serialization;
using AgenticAi.Application.Memory;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Memory;

/// <summary>
/// A run's lease is one item in the run's partition of the checkpoints container. Creating it fails with 409 if it
/// exists, so only one instance can hold it. Its time-to-live is short and the holder renews it, so the lease of an
/// instance that stopped expires and the run can be resumed elsewhere. See decision 19.
/// </summary>
internal sealed partial class CosmosRunLeases(
    CosmosClient cosmos, IOptions<MemoryOptions> options, TimeProvider time, ILogger<CosmosRunLeases> logger) : IRunLeases
{
    internal const string LeaseId = "lease";

    private Container Container => cosmos.GetContainer(options.Value.Database, options.Value.Checkpoints);

    private TimeProvider Time => time;

    private TimeSpan Lifetime => options.Value.RunLeaseLifetime;

    public async Task<IAsyncDisposable?> TryTakeAsync(string runId, TimeSpan holdFor, CancellationToken cancellationToken)
    {
        var lease = new Lease(LeaseId, runId, (int)Math.Ceiling(options.Value.RunLeaseLifetime.TotalSeconds));
        try
        {
            var created = await Container.CreateItemAsync(lease, new PartitionKey(runId), cancellationToken: cancellationToken);
            return new Held(this, lease, created.ETag, time.GetUtcNow() + holdFor);
        }
        catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.Conflict)
        {
            return null;
        }
    }

    [LoggerMessage(LogLevel.Warning, "The lease on run {RunId} was lost before the run ended.")]
    private partial void LogLost(string runId);

    /// <param name="Ttl">Seconds until Cosmos DB deletes the item, unless it is renewed first.</param>
    internal sealed record Lease([property: JsonPropertyName("id")] string Id, string RunId, int Ttl);

    /// <summary>Renews the lease until it is released or its time is up, then deletes it.</summary>
    private sealed class Held : IAsyncDisposable
    {
        private readonly CosmosRunLeases _owner;
        private readonly Lease _lease;
        private readonly DateTimeOffset _until;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _renewing;
        private string _etag;

        public Held(CosmosRunLeases owner, Lease lease, string etag, DateTimeOffset until)
        {
            _owner = owner;
            _lease = lease;
            _etag = etag;
            _until = until;
            _renewing = RenewAsync(_stop.Token);
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _renewing;
            _stop.Dispose();

            // Only this holder's lease: if it was lost and taken by another instance, the etag no longer matches.
            try
            {
                await _owner.Container.DeleteItemAsync<Lease>(
                    _lease.Id, new PartitionKey(_lease.RunId), new ItemRequestOptions { IfMatchEtag = _etag });
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
            {
                // Already expired, or deleted with the rest of the run.
            }
        }

        // Replacing the item restarts its time-to-live.
        private async Task RenewAsync(CancellationToken cancellationToken)
        {
            var every = _owner.Lifetime / 3;
            try
            {
                while (true)
                {
                    await Task.Delay(every, _owner.Time, cancellationToken);
                    if (_owner.Time.GetUtcNow() >= _until)
                    {
                        return;
                    }

                    var renewed = await _owner.Container.ReplaceItemAsync(
                        _lease, _lease.Id, new PartitionKey(_lease.RunId), new ItemRequestOptions { IfMatchEtag = _etag }, cancellationToken);
                    _etag = renewed.ETag;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Released.
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
            {
                _owner.LogLost(_lease.RunId);
            }
            catch (Exception exception) when (exception is CosmosException or HttpRequestException)
            {
                // A renewal that failed for another reason leaves the lease to expire, as if this instance had stopped.
                _owner.LogLost(_lease.RunId);
            }
        }
    }
}
