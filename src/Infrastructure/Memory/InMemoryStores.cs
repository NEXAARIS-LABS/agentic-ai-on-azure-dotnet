using System.Collections.Concurrent;
using System.Text.Json;
using AgenticAi.Application.Memory;
using AgenticAi.Domain;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace AgenticAi.Infrastructure.Memory;

/// <summary>Conversation memory in the API's own memory, lost when it stops. For tests.</summary>
public sealed class InMemoryConversationMemory : IConversationMemory
{
    // Keyed by user and session, so that one user's turns are never read back for another.
    private readonly ConcurrentDictionary<(string User, string Session), List<Message>> _sessions = new();

    public Task<IReadOnlyList<Message>> LoadAsync(string userId, string sessionId, CancellationToken cancellationToken)
    {
        var messages = _sessions.GetValueOrDefault((userId, sessionId)) ?? [];
        lock (messages)
        {
            return Task.FromResult<IReadOnlyList<Message>>([.. messages]);
        }
    }

    public Task AppendAsync(string userId, string sessionId, string question, string answer, CancellationToken cancellationToken)
    {
        var messages = _sessions.GetOrAdd((userId, sessionId), _ => []);
        lock (messages)
        {
            messages.Add(new Message(Speaker.User, question));
            messages.Add(new Message(Speaker.Assistant, answer));
        }

        return Task.CompletedTask;
    }
}

/// <summary>Run checkpoints in the API's own memory, lost when it stops. For tests.</summary>
public sealed class InMemoryRunStore : JsonCheckpointStore, IRunStore
{
    private readonly ConcurrentDictionary<string, List<(CheckpointInfo Key, string? Parent, JsonElement State)>> _runs = new();
    private readonly ConcurrentDictionary<string, string> _owners = new();

    /// <summary>How many checkpoints each run has. Tests use it.</summary>
    public int Count(string runId) => _runs.TryGetValue(runId, out var run) ? run.Count : 0;

    public override ValueTask<CheckpointInfo> CreateCheckpointAsync(string sessionId, JsonElement value, CheckpointInfo? parent = null)
    {
        var key = new CheckpointInfo(sessionId, Guid.NewGuid().ToString("N"));
        var run = _runs.GetOrAdd(sessionId, _ => []);
        lock (run)
        {
            run.Add((key, parent?.CheckpointId, value.Clone()));
        }

        return ValueTask.FromResult(key);
    }

    public override ValueTask<JsonElement> RetrieveCheckpointAsync(string sessionId, CheckpointInfo key)
    {
        var run = _runs[sessionId];
        lock (run)
        {
            return ValueTask.FromResult(run.Single(item => item.Key.Equals(key)).State);
        }
    }

    public override ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string sessionId, CheckpointInfo? withParent = null)
    {
        var run = _runs.GetValueOrDefault(sessionId) ?? [];
        lock (run)
        {
            return ValueTask.FromResult<IEnumerable<CheckpointInfo>>(
                [.. run.Where(item => withParent is null || item.Parent == withParent.CheckpointId).Select(item => item.Key)]);
        }
    }

    public Task SaveOwnerAsync(string runId, string userId, CancellationToken cancellationToken)
    {
        _owners[runId] = userId;
        return Task.CompletedTask;
    }

    public Task<string?> FindOwnerAsync(string runId, CancellationToken cancellationToken) =>
        Task.FromResult(_owners.GetValueOrDefault(runId));

    public Task DeleteRunAsync(string runId, CancellationToken cancellationToken)
    {
        _runs.TryRemove(runId, out _);
        _owners.TryRemove(runId, out _);
        return Task.CompletedTask;
    }
}

/// <summary>The daily token counts in the API's own memory, lost when it stops. For tests.</summary>
public sealed class InMemoryUsageLedger(TimeProvider time) : IUsageLedger
{
    private readonly ConcurrentDictionary<(string User, DateOnly Day), long> _tokens = new();

    public InMemoryUsageLedger()
        : this(TimeProvider.System)
    {
    }

    public Task<long> TokensUsedTodayAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult(_tokens.GetValueOrDefault((userId, Today())));

    public Task AddTokensAsync(string userId, long tokens, CancellationToken cancellationToken)
    {
        _tokens.AddOrUpdate((userId, Today()), tokens, (_, used) => used + tokens);
        return Task.CompletedTask;
    }

    private DateOnly Today() => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
}

/// <summary>Request counts in the API's own memory, so each instance counts only its own. For tests and local runs.</summary>
public sealed class InMemoryRequestCounter(TimeProvider time) : IRequestCounter
{
    private readonly ConcurrentDictionary<(string User, DateTimeOffset Minute), long> _counts = new();

    public InMemoryRequestCounter()
        : this(TimeProvider.System)
    {
    }

    public Task<RequestCount> CountAsync(string userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var minute = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero);

        // Earlier minutes are never read again.
        foreach (var key in _counts.Keys.Where(key => key.Minute < minute))
        {
            _counts.TryRemove(key, out _);
        }

        var total = _counts.AddOrUpdate((userId, minute), 1, (_, count) => count + 1);
        return Task.FromResult(new RequestCount(total, minute.AddMinutes(1)));
    }
}

/// <summary>Run leases in the API's own memory, so they only work within one instance. For tests.</summary>
public sealed class InMemoryRunLeases(TimeProvider time) : IRunLeases
{
    private readonly ConcurrentDictionary<string, Held> _held = new();

    public InMemoryRunLeases()
        : this(TimeProvider.System)
    {
    }

    public Task<IAsyncDisposable?> TryTakeAsync(string runId, TimeSpan holdFor, CancellationToken cancellationToken)
    {
        var lease = new Held(this, runId, time.GetUtcNow() + holdFor);
        while (true)
        {
            if (_held.TryAdd(runId, lease))
            {
                return Task.FromResult<IAsyncDisposable?>(lease);
            }

            // A lease whose time is up counts as released, as one in Cosmos DB would have expired.
            if (_held.TryGetValue(runId, out var current) && current.Until > time.GetUtcNow())
            {
                return Task.FromResult<IAsyncDisposable?>(null);
            }

            _held.TryRemove(KeyValuePair.Create(runId, current!));
        }
    }

    private sealed class Held(InMemoryRunLeases leases, string runId, DateTimeOffset until) : IAsyncDisposable
    {
        public DateTimeOffset Until => until;

        public ValueTask DisposeAsync()
        {
            leases._held.TryRemove(KeyValuePair.Create(runId, this));
            return ValueTask.CompletedTask;
        }
    }
}
