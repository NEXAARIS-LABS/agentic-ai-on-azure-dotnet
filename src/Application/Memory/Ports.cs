using System.Text.Json;
using AgenticAi.Domain;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace AgenticAi.Application.Memory;

/// <summary>
/// The turns of each conversation, so that a follow-up question makes sense. Only the questions and the final answers
/// are kept, never passages, rows or tool arguments, and they expire.
/// </summary>
public interface IConversationMemory
{
    /// <summary>The turns so far, oldest first. Empty for a new or expired session.</summary>
    Task<IReadOnlyList<Message>> LoadAsync(string sessionId, CancellationToken cancellationToken);

    Task AppendAsync(string sessionId, string question, string answer, CancellationToken cancellationToken);
}

/// <summary>
/// The checkpoints of agent runs, saved after each step. They hold evidence, including rows, so they expire, and a
/// run's checkpoints are deleted when it completes.
/// </summary>
public interface IRunStore : ICheckpointStore<JsonElement>
{
    Task DeleteRunAsync(string runId, CancellationToken cancellationToken);
}
