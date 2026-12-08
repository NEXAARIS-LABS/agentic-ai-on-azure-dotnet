using System.Text.Json;
using AgenticAi.Domain;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace AgenticAi.Application.Memory;

/// <summary>
/// The turns of each conversation, so that a follow-up question makes sense. Only the questions and the final answers
/// are kept, never passages, rows or tool arguments, and they expire. Each turn belongs to the user who asked it, and
/// a user is only ever given their own turns, even with another user's session id.
/// </summary>
public interface IConversationMemory
{
    /// <summary>The user's turns so far in the session, oldest first. Empty for a new or expired session.</summary>
    Task<IReadOnlyList<Message>> LoadAsync(string userId, string sessionId, CancellationToken cancellationToken);

    Task AppendAsync(string userId, string sessionId, string question, string answer, CancellationToken cancellationToken);
}

/// <summary>
/// The checkpoints of agent runs, saved after each step, and who started each run. They hold evidence, including
/// rows, so they expire, and a run's checkpoints are deleted when it completes.
/// </summary>
public interface IRunStore : ICheckpointStore<JsonElement>
{
    /// <summary>Records the user who started the run. Only they can resume it.</summary>
    Task SaveOwnerAsync(string runId, string userId, CancellationToken cancellationToken);

    /// <summary>The user who started the run, or null if there is no such run or it has expired.</summary>
    Task<string?> FindOwnerAsync(string runId, CancellationToken cancellationToken);

    Task DeleteRunAsync(string runId, CancellationToken cancellationToken);
}

/// <summary>
/// The tokens each user's questions have used today, in UTC, for the daily budget. Shared by every instance of the API.
/// </summary>
public interface IUsageLedger
{
    Task<long> TokensUsedTodayAsync(string userId, CancellationToken cancellationToken);

    Task AddTokensAsync(string userId, long tokens, CancellationToken cancellationToken);
}

/// <summary>
/// How many requests each user has made in the current minute, in UTC, for the rate limit. Shared by every instance of
/// the API, so that adding instances doesn't raise the limit.
/// </summary>
public interface IRequestCounter
{
    /// <summary>
    /// Counts one more request from the user in the current minute and returns the minute's total, including it, with
    /// the time that minute ends.
    /// </summary>
    Task<RequestCount> CountAsync(string userId, CancellationToken cancellationToken);
}

/// <summary>A user's requests in one minute, and when that minute ends and the count starts again.</summary>
public readonly record struct RequestCount(long Total, DateTimeOffset WindowEnds);

/// <summary>
/// Which runs are executing, on this API instance or any other, so that a run is never executed twice at once.
/// </summary>
public interface IRunLeases
{
    /// <summary>
    /// Takes the lease on a run, or returns null if it is already held. The lease is kept alive until it is disposed,
    /// or until <paramref name="holdFor"/> has passed, so that a reply that is never read can't hold a run for ever.
    /// </summary>
    Task<IAsyncDisposable?> TryTakeAsync(string runId, TimeSpan holdFor, CancellationToken cancellationToken);
}
