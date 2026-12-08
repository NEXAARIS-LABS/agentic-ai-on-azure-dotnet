using System.Net;
using System.Text.Json;
using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using AgenticAi.Infrastructure.Memory;
using AgenticAi.Infrastructure.Prompts;
using AgenticAi.UnitTests;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgenticAi.DataTests;

/// <summary>The Cosmos DB adapters for conversation memory and run checkpoints, against the emulator.</summary>
[Collection<CosmosStore>]
public class CosmosMemoryTests(CosmosApp cosmos)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Remembers_the_latest_turns_of_a_session_oldest_first()
    {
        var memory = new CosmosConversationMemory(cosmos.Client, Options(maxTurns: 2), TimeProvider.System);
        var session = NewId();

        await memory.AppendAsync("user-1", session, "First?", "One.", Cancellation);
        await memory.AppendAsync("user-1", session, "Second?", "Two.", Cancellation);
        await memory.AppendAsync("user-1", session, "Third?", "Three.", Cancellation);

        Assert.Equal(
            ["Second?", "Two.", "Third?", "Three."],
            (await memory.LoadAsync("user-1", session, Cancellation)).Select(message => message.Text));
        Assert.Empty(await memory.LoadAsync("user-1", NewId(), Cancellation));
    }

    [Fact]
    public async Task Never_reads_back_another_users_turns_even_with_their_session_id()
    {
        var memory = new CosmosConversationMemory(cosmos.Client, Options(), TimeProvider.System);
        var session = NewId();

        await memory.AppendAsync("user-1", session, "What is my order number?", "It is 1042.", Cancellation);
        await memory.AppendAsync("user-2", session, "And mine?", "It is 2077.", Cancellation);

        Assert.Equal(["What is my order number?", "It is 1042."], (await memory.LoadAsync("user-1", session, Cancellation)).Select(message => message.Text));
        Assert.Equal(["And mine?", "It is 2077."], (await memory.LoadAsync("user-2", session, Cancellation)).Select(message => message.Text));
        Assert.Empty(await memory.LoadAsync("user-3", session, Cancellation));
    }

    [Fact]
    public async Task Keeps_only_the_question_and_answer_with_a_time_to_live()
    {
        var memory = new CosmosConversationMemory(cosmos.Client, Options(), TimeProvider.System);
        var session = NewId();

        await memory.AppendAsync("user-1", session, "How much leave do I get?", "25 days.", Cancellation);

        var item = await ReadOneAsync(cosmos.Client.GetContainer("agents", "conversations"), session);
        Assert.Equal(["answer", "createdAt", "id", "question", "sessionId", "ttl", "userId"], Fields(item));
        Assert.Equal(86_400, item.GetProperty("ttl").GetInt32());
    }

    [Fact]
    public void Uses_plain_http_to_the_emulator_on_every_computer()
    {
        Assert.Equal("http", cosmos.Client.Endpoint.Scheme);
        Assert.True(cosmos.Client.Endpoint.IsLoopback);
    }

    [Theory]
    [InlineData("conversations", "/sessionId", 86_400)]
    [InlineData("checkpoints", "/runId", 3_600)]
    [InlineData("usage", "/userId", 172_800)]
    [InlineData("limits", "/userId", 120)]
    public async Task Creates_each_container_with_its_partition_key_and_time_to_live(string name, string partitionKey, int timeToLive)
    {
        var container = await cosmos.Client.GetContainer("agents", name).ReadContainerAsync(cancellationToken: Cancellation);

        Assert.Equal(partitionKey, container.Resource.PartitionKeyPath);
        Assert.Equal(timeToLive, container.Resource.DefaultTimeToLive);
    }

    [Fact]
    public async Task Adds_up_each_users_tokens_for_the_day_including_replies_that_end_at_once()
    {
        var ledger = new CosmosUsageLedger(cosmos.Client, Options(), TimeProvider.System);
        var user = NewId();
        var other = NewId();

        await Task.WhenAll(Enumerable.Range(1, 5).Select(_ => ledger.AddTokensAsync(user, 100, Cancellation)));
        await ledger.AddTokensAsync(other, 7, Cancellation);

        Assert.Equal(500, await ledger.TokensUsedTodayAsync(user, Cancellation));
        Assert.Equal(7, await ledger.TokensUsedTodayAsync(other, Cancellation));
        Assert.Equal(0, await ledger.TokensUsedTodayAsync(NewId(), Cancellation));
    }

    [Fact]
    public async Task Counts_each_users_requests_in_the_minute_including_requests_that_arrive_at_once()
    {
        // A fixed time, so the counts can't straddle two minutes. Each run uses new users.
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 9, 30, 15, TimeSpan.Zero));
        var counter = new CosmosRequestCounter(cosmos.Client, Options(), clock);
        var user = NewId();
        var other = NewId();

        var counts = await Task.WhenAll(Enumerable.Range(1, 5).Select(_ => counter.CountAsync(user, Cancellation)));

        Assert.Equal([1L, 2, 3, 4, 5], counts.Select(count => count.Total).Order());
        Assert.All(counts, count => Assert.Equal(new DateTimeOffset(2026, 12, 8, 9, 31, 0, TimeSpan.Zero), count.WindowEnds));
        Assert.Equal(1, (await counter.CountAsync(other, Cancellation)).Total);
        var item = await ReadOneAsync(cosmos.Client.GetContainer("agents", "limits"), user);
        Assert.Equal(["count", "id", "ttl", "userId"], Fields(item));
        Assert.Equal(120, item.GetProperty("ttl").GetInt32());
    }

    [Fact]
    public async Task Lists_checkpoints_oldest_first_finds_them_by_parent_and_deletes_a_run()
    {
        var store = new CosmosRunStore(cosmos.Client, Options(), TimeProvider.System);
        var run = NewId();

        var first = await store.CreateCheckpointAsync(run, JsonSerializer.SerializeToElement(new { step = 1 }));
        var second = await store.CreateCheckpointAsync(run, JsonSerializer.SerializeToElement(new { step = 2 }), first);
        var third = await store.CreateCheckpointAsync(run, JsonSerializer.SerializeToElement(new { step = 3 }), second);

        Assert.Equal([first, second, third], await store.RetrieveIndexAsync(run));
        Assert.Equal([second], await store.RetrieveIndexAsync(run, first));
        Assert.Equal(2, (await store.RetrieveCheckpointAsync(run, second)).GetProperty("step").GetInt32());

        await store.DeleteRunAsync(run, Cancellation);
        Assert.Empty(await store.RetrieveIndexAsync(run));
    }

    [Fact]
    public async Task Keeps_a_runs_owner_out_of_its_checkpoints_and_deletes_it_with_the_run()
    {
        var store = new CosmosRunStore(cosmos.Client, Options(), TimeProvider.System);
        var run = NewId();

        await store.SaveOwnerAsync(run, "user-1", Cancellation);
        var checkpoint = await store.CreateCheckpointAsync(run, JsonSerializer.SerializeToElement(new { step = 1 }));

        Assert.Equal("user-1", await store.FindOwnerAsync(run, Cancellation));
        Assert.Equal([checkpoint], await store.RetrieveIndexAsync(run));
        Assert.Null(await store.FindOwnerAsync(NewId(), Cancellation));

        await store.DeleteRunAsync(run, Cancellation);
        Assert.Null(await store.FindOwnerAsync(run, Cancellation));
    }

    [Fact]
    public async Task Gives_a_runs_lease_to_one_instance_at_a_time_and_keeps_it_while_renewed()
    {
        var options = Options(leaseLifetime: TimeSpan.FromSeconds(3));
        var first = new CosmosRunLeases(cosmos.Client, options, TimeProvider.System, NullLogger<CosmosRunLeases>.Instance);
        var second = new CosmosRunLeases(cosmos.Client, options, TimeProvider.System, NullLogger<CosmosRunLeases>.Instance);
        var run = NewId();

        var held = await first.TryTakeAsync(run, TimeSpan.FromMinutes(1), Cancellation);
        Assert.NotNull(held);

        // Longer than the lease lasts without renewal.
        await Task.Delay(TimeSpan.FromSeconds(8), Cancellation);
        Assert.Null(await second.TryTakeAsync(run, TimeSpan.FromMinutes(1), Cancellation));

        await held.DisposeAsync();
        var taken = await second.TryTakeAsync(run, TimeSpan.FromMinutes(1), Cancellation);
        Assert.NotNull(taken);
        await taken.DisposeAsync();
    }

    [Fact]
    public async Task Frees_the_lease_of_an_instance_that_stopped()
    {
        var leases = new CosmosRunLeases(cosmos.Client, Options(), TimeProvider.System, NullLogger<CosmosRunLeases>.Instance);
        var run = NewId();

        // What an instance that stopped leaves behind: a lease nobody renews.
        await cosmos.Client.GetContainer("agents", "checkpoints").CreateItemAsync(
            new CosmosRunLeases.Lease(CosmosRunLeases.LeaseId, run, 2), new PartitionKey(run), cancellationToken: Cancellation);
        Assert.Null(await leases.TryTakeAsync(run, TimeSpan.FromMinutes(1), Cancellation));

        IAsyncDisposable? taken = null;
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (taken is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
            taken = await leases.TryTakeAsync(run, TimeSpan.FromMinutes(1), Cancellation);
        }

        Assert.NotNull(taken);
        await taken.DisposeAsync();
    }

    [Fact]
    public async Task Doesnt_resume_on_a_second_instance_a_run_that_the_first_is_still_executing()
    {
        var store = new CosmosRunStore(cosmos.Client, Options(), TimeProvider.System);
        var release = new TaskCompletionSource();
        var model = new AgentModel
        {
            BeforeCall = async (prompt, cancellationToken) =>
            {
                if (prompt == "data")
                {
                    await release.Task.WaitAsync(cancellationToken);
                }
            },
        };

        // Two API instances: each has its own use case and leases, and they share the database.
        var first = CreateChat(model, store, new CountingSearch());
        var second = CreateChat(model, store, new CountingSearch());
        Assert.True(Conversation.TryCreate([new(Speaker.User, "How many tickets does Anna Cole have?")], out var conversation, out _));

        var reply = await first.ReplyAsync(TestUsers.DocumentsAndData, NewId(), conversation, Cancellation);
        var reading = reply.Parts.ToListAsync(Cancellation).AsTask();
        while (!model.RequestsFor("data").Any())
        {
            await Task.Delay(50, Cancellation);
        }

        Assert.Equal(ResumeStatus.Running, (await second.ResumeAsync(reply.RunId!, TestUsers.DocumentsAndData, Cancellation)).Status);
        Assert.Equal(ResumeStatus.NotFound, (await second.ResumeAsync(reply.RunId!, TestUsers.Other, Cancellation)).Status);

        release.SetResult();
        await reading;
        Assert.True(reply.IsComplete);
        await store.DeleteRunAsync(reply.RunId!, Cancellation);
    }

    [Fact]
    public async Task Deletes_an_item_when_its_time_to_live_runs_out()
    {
        var container = cosmos.Client.GetContainer("agents", "checkpoints");
        var run = NewId();
        await container.CreateItemAsync(new { id = "short", runId = run, ttl = 1 }, new PartitionKey(run), cancellationToken: Cancellation);

        var deadline = DateTime.UtcNow.AddSeconds(60);
        var deleted = false;
        while (!deleted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
            try
            {
                await container.ReadItemAsync<JsonElement>("short", new PartitionKey(run), cancellationToken: Cancellation);
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.NotFound)
            {
                deleted = true;
            }
        }

        Assert.True(deleted, "The emulator kept an item after its time-to-live ran out.");
    }

    [Fact]
    public async Task Resumes_a_stopped_run_from_its_Cosmos_checkpoint_without_repeating_finished_steps()
    {
        var store = new CosmosRunStore(cosmos.Client, Options(), TimeProvider.System);
        var search = new CountingSearch();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var stopOnce = true;
        var model = new AgentModel
        {
            Plan = """{"steps":[{"specialist":"documents","task":"Find how long a refund takes."},{"specialist":"data","task":"List the support tickets of Anna Cole."}]}""",
            BeforeCall = async (prompt, cancellationToken) =>
            {
                if (prompt == "data" && stopOnce)
                {
                    stopOnce = false;
                    await AgentModel.StopDuringCallAsync(stop, cancellationToken);
                }
            },
        };
        var chat = CreateChat(model, store, search);
        Assert.True(Conversation.TryCreate([new(Speaker.User, "How many tickets does Anna Cole have?")], out var conversation, out _));

        var first = await chat.ReplyAsync(TestUsers.DocumentsAndData, NewId(), conversation, stop.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await first.Parts.ToListAsync(stop.Token));
        Assert.NotEmpty(await store.RetrieveIndexAsync(first.RunId!));

        var resumed = (await chat.ResumeAsync(first.RunId!, TestUsers.DocumentsAndData, Cancellation)).Reply!;
        var parts = await resumed.Parts.ToListAsync(Cancellation);

        Assert.True(resumed.IsComplete);
        Assert.Equal(1, search.Calls);
        Assert.DoesNotContain(parts, part => part is StepPart { Step.Agent: "retriever" });
        Assert.Contains(parts, part => part is StepPart { Step: { Agent: "data", Status: "done" } });
        await store.DeleteRunAsync(first.RunId!, Cancellation);
    }

    private AgentChatUseCase CreateChat(AgentModel model, CosmosRunStore store, CountingSearch search) =>
        new(
            model, PromptProvider.Load(), ToolDescriptionProvider.Load(), search, new OneTicket(), store,
            new CosmosRunLeases(cosmos.Client, Options(), TimeProvider.System, NullLogger<CosmosRunLeases>.Instance),
            Microsoft.Extensions.Options.Options.Create(new ModelOptions { Name = "test-model" }),
            Microsoft.Extensions.Options.Options.Create(new AgentOptions()),
            TimeProvider.System, NullLogger<AgentChatUseCase>.Instance);

    private static IOptions<MemoryOptions> Options(int maxTurns = 20, TimeSpan? leaseLifetime = null) =>
        Microsoft.Extensions.Options.Options.Create(new MemoryOptions { MaxTurns = maxTurns, RunLeaseLifetime = leaseLifetime ?? TimeSpan.FromSeconds(60) });

    private static string NewId() => Guid.NewGuid().ToString("N");

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static List<string> Fields(JsonElement item) =>
        [.. item.EnumerateObject().Select(property => property.Name).Where(name => !name.StartsWith('_')).Order(StringComparer.Ordinal)];

    private static async Task<JsonElement> ReadOneAsync(Container container, string partition)
    {
        using var feed = container.GetItemQueryIterator<JsonElement>(
            "SELECT * FROM c", requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(partition) });
        return Assert.Single(await feed.ReadNextAsync(Cancellation));
    }

    private sealed class CountingSearch : IKnowledgeSearch
    {
        private int _calls;

        public int Calls => _calls;

        public Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult<IReadOnlyList<FoundChunk>>(
                [new("id-1", "refunds.md", "How refunds are paid", null, "Refunds go back to the original card within 5 working days.")]);
        }
    }

    private sealed class OneTicket : IDataTools
    {
        public Task<IReadOnlyList<AIFunction>?> GetToolsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AIFunction>?>(
                [AIFunctionFactory.Create(
                    (string? status = null) => new DataToolResult(
                        [new Dictionary<string, JsonElement> { ["ticketId"] = JsonSerializer.SerializeToElement(505) }], 1, false),
                    new AIFunctionFactoryOptions { Name = "list_tickets", MarshalResult = (result, _, _) => new(result) })]);
    }
}
