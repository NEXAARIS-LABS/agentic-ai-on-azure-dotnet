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
    private readonly ConcurrentDictionary<string, List<Message>> _sessions = new();

    public Task<IReadOnlyList<Message>> LoadAsync(string sessionId, CancellationToken cancellationToken)
    {
        var messages = _sessions.GetValueOrDefault(sessionId) ?? [];
        lock (messages)
        {
            return Task.FromResult<IReadOnlyList<Message>>([.. messages]);
        }
    }

    public Task AppendAsync(string sessionId, string question, string answer, CancellationToken cancellationToken)
    {
        var messages = _sessions.GetOrAdd(sessionId, _ => []);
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

    public Task DeleteRunAsync(string runId, CancellationToken cancellationToken)
    {
        _runs.TryRemove(runId, out _);
        return Task.CompletedTask;
    }
}
