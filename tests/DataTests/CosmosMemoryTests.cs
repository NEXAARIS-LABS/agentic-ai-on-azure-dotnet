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

        await memory.AppendAsync(session, "First?", "One.", Cancellation);
        await memory.AppendAsync(session, "Second?", "Two.", Cancellation);
        await memory.AppendAsync(session, "Third?", "Three.", Cancellation);

        Assert.Equal(
            ["Second?", "Two.", "Third?", "Three."],
            (await memory.LoadAsync(session, Cancellation)).Select(message => message.Text));
        Assert.Empty(await memory.LoadAsync(NewId(), Cancellation));
    }

    [Fact]
    public async Task Keeps_only_the_question_and_answer_with_a_time_to_live()
    {
        var memory = new CosmosConversationMemory(cosmos.Client, Options(), TimeProvider.System);
        var session = NewId();

        await memory.AppendAsync(session, "How much leave do I get?", "25 days.", Cancellation);

        var item = await ReadOneAsync(cosmos.Client.GetContainer("agents", "conversations"), session);
        Assert.Equal(["answer", "createdAt", "id", "question", "sessionId", "ttl"], Fields(item));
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
    public async Task Creates_each_container_with_its_partition_key_and_time_to_live(string name, string partitionKey, int timeToLive)
    {
        var container = await cosmos.Client.GetContainer("agents", name).ReadContainerAsync(cancellationToken: Cancellation);

        Assert.Equal(partitionKey, container.Resource.PartitionKeyPath);
        Assert.Equal(timeToLive, container.Resource.DefaultTimeToLive);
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
                    await stop.CancelAsync();

                    // As if the API stopped: this call doesn't finish.
                    cancellationToken.ThrowIfCancellationRequested();
                }
            },
        };
        var chat = new AgentChatUseCase(
            model, PromptProvider.Load(), ToolDescriptionProvider.Load(), search, new OneTicket(), store,
            Microsoft.Extensions.Options.Options.Create(new ModelOptions { Name = "test-model" }),
            Microsoft.Extensions.Options.Options.Create(new AgentOptions()),
            TimeProvider.System, NullLogger<AgentChatUseCase>.Instance);
        Assert.True(Conversation.TryCreate([new(Speaker.User, "How many tickets does Anna Cole have?")], out var conversation, out _));

        var first = await chat.ReplyAsync(NewId(), conversation, stop.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await first.Parts.ToListAsync(stop.Token));
        Assert.NotEmpty(await store.RetrieveIndexAsync(first.RunId!));

        var resumed = (await chat.ResumeAsync(first.RunId!, Cancellation)).Reply!;
        var parts = await resumed.Parts.ToListAsync(Cancellation);

        Assert.True(resumed.IsComplete);
        Assert.Equal(1, search.Calls);
        Assert.DoesNotContain(parts, part => part is StepPart { Step.Agent: "retriever" });
        Assert.Contains(parts, part => part is StepPart { Step: { Agent: "data", Status: "done" } });
        await store.DeleteRunAsync(first.RunId!, Cancellation);
    }

    private static IOptions<MemoryOptions> Options(int maxTurns = 20) =>
        Microsoft.Extensions.Options.Options.Create(new MemoryOptions { MaxTurns = maxTurns });

    private static string NewId() => Guid.NewGuid().ToString("N");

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
