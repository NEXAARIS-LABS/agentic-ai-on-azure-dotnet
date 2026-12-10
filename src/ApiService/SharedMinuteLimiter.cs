using System.Threading.RateLimiting;
using AgenticAi.Application.Memory;

namespace AgenticAi.ApiService;

/// <summary>
/// One user's questions-a-minute limit, counted in the store that every API instance shares, so that more instances
/// don't allow more questions. The window is each minute in UTC. The store is Cosmos DB: Azure Cosmos DB in Azure, and
/// its emulator locally. Only tests count in memory, with Memory:Store set to InMemory.
/// </summary>
internal sealed class SharedMinuteLimiter(IRequestCounter counter, string userId, int limit, TimeProvider time) : RateLimiter
{
    private long _lastUsed = time.GetTimestamp();

    /// <summary>How long since the last request, so that ASP.NET Core can drop the limiters of users who have gone.</summary>
    public override TimeSpan? IdleDuration => time.GetElapsedTime(Interlocked.Read(ref _lastUsed));

    public override RateLimiterStatistics? GetStatistics() => null;

    // The rate limiting middleware tries this first, without waiting, and calls AcquireAsync when it isn't granted.
    // Counting needs a call to the store, so it is never granted here.
    protected override RateLimitLease AttemptAcquireCore(int permitCount) => Lease.NotYetCounted;

    protected override async ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _lastUsed, time.GetTimestamp());
        var counted = await counter.CountAsync(userId, cancellationToken);
        if (counted.Total <= limit)
        {
            return Lease.Granted;
        }

        return new Lease(false, RetryAfter(counted.WindowEnds, time.GetUtcNow()));
    }

    /// <summary>
    /// Whole seconds until the counted minute ends, and at least one: if it has already ended, because the store was
    /// slow to answer, the next question will be counted in a new minute.
    /// </summary>
    internal static TimeSpan RetryAfter(DateTimeOffset windowEnds, DateTimeOffset now) =>
        TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling((windowEnds - now).TotalSeconds)));

    private sealed class Lease(bool acquired, TimeSpan? retryAfter) : RateLimitLease
    {
        public static readonly Lease Granted = new(true, null);

        public static readonly Lease NotYetCounted = new(false, null);

        public override bool IsAcquired => acquired;

        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = retryAfter;
            return retryAfter is not null && metadataName == MetadataName.RetryAfter.Name;
        }
    }
}
