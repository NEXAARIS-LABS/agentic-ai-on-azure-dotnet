using AgenticAi.Application.Memory;
using AgenticAi.Infrastructure.Memory;

namespace AgenticAi.UnitTests;

/// <summary>The in-memory stores the tests use, which must keep users apart as the Cosmos DB ones do.</summary>
public class InMemoryStoresTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Gives_each_user_only_their_own_turns_of_a_session()
    {
        var memory = new InMemoryConversationMemory();

        await memory.AppendAsync("user-1", "session", "How much leave do I get?", "25 days.", Cancellation);

        Assert.Equal(2, (await memory.LoadAsync("user-1", "session", Cancellation)).Count);
        Assert.Empty(await memory.LoadAsync("user-2", "session", Cancellation));
    }

    [Fact]
    public async Task Forgets_a_runs_owner_with_the_run()
    {
        var runs = new InMemoryRunStore();

        await runs.SaveOwnerAsync("run", "user-1", Cancellation);
        Assert.Equal("user-1", await runs.FindOwnerAsync("run", Cancellation));

        await runs.DeleteRunAsync("run", Cancellation);
        Assert.Null(await runs.FindOwnerAsync("run", Cancellation));
    }

    [Fact]
    public async Task Gives_a_runs_lease_to_one_holder_at_a_time()
    {
        var leases = new InMemoryRunLeases();

        var first = await leases.TryTakeAsync("run", TimeSpan.FromMinutes(5), Cancellation);
        Assert.NotNull(first);
        Assert.Null(await leases.TryTakeAsync("run", TimeSpan.FromMinutes(5), Cancellation));

        await first.DisposeAsync();
        Assert.NotNull(await leases.TryTakeAsync("run", TimeSpan.FromMinutes(5), Cancellation));
    }

    [Fact]
    public async Task Frees_a_lease_whose_time_is_up_even_if_it_was_never_released()
    {
        var clock = new ManualClock();
        var leases = new InMemoryRunLeases(clock);
        var abandoned = await leases.TryTakeAsync("run", TimeSpan.FromMinutes(5), Cancellation);

        clock.Advance(TimeSpan.FromMinutes(6));
        var taken = await leases.TryTakeAsync("run", TimeSpan.FromMinutes(5), Cancellation);

        // Releasing the old lease late doesn't release the new one.
        await abandoned!.DisposeAsync();
        Assert.NotNull(taken);
        Assert.Null(await leases.TryTakeAsync("run", TimeSpan.FromMinutes(5), Cancellation));
    }

    [Fact]
    public async Task Counts_each_users_requests_in_the_current_minute_and_starts_again_the_next()
    {
        var clock = new ManualClock();
        var counter = new InMemoryRequestCounter(clock);

        var endOfFirstMinute = new DateTimeOffset(2026, 12, 6, 9, 1, 0, TimeSpan.Zero);
        Assert.Equal(new RequestCount(1, endOfFirstMinute), await counter.CountAsync("user-1", Cancellation));
        Assert.Equal(new RequestCount(2, endOfFirstMinute), await counter.CountAsync("user-1", Cancellation));
        Assert.Equal(new RequestCount(1, endOfFirstMinute), await counter.CountAsync("user-2", Cancellation));

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(new RequestCount(3, endOfFirstMinute), await counter.CountAsync("user-1", Cancellation));

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new RequestCount(1, endOfFirstMinute.AddMinutes(1)), await counter.CountAsync("user-1", Cancellation));
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
