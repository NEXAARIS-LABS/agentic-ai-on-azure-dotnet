using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Agents;

/// <summary>Counts the model calls and tokens of each agent in a run, so the limits can be checked and reported.</summary>
internal sealed class RunUsage
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, AgentUsage> _usage = [];
    private readonly ChatReply? _reply;

    /// <param name="earlier">What the run used before it was resumed.</param>
    /// <param name="reply">The reply whose tokens these are. Only calls made from now on are added to it, so that the daily budget doesn't count them twice.</param>
    public RunUsage(IEnumerable<AgentUsage> earlier, ChatReply? reply = null)
    {
        _reply = reply;
        foreach (var usage in earlier)
        {
            _usage[usage.Agent] = usage;
        }
    }

    public long TotalTokens
    {
        get
        {
            lock (_lock)
            {
                return _usage.Values.Sum(usage => usage.TotalTokens);
            }
        }
    }

    /// <summary>Takes the usage from a checkpoint, if nothing has been counted since the run resumed.</summary>
    public void Restore(IEnumerable<AgentUsage> earlier)
    {
        lock (_lock)
        {
            if (_usage.Count > 0)
            {
                return;
            }

            foreach (var usage in earlier)
            {
                _usage[usage.Agent] = usage;
            }
        }
    }

    public void Add(string agent, UsageDetails? details)
    {
        _reply?.AddTokens((details?.InputTokenCount ?? 0) + (details?.OutputTokenCount ?? 0));
        lock (_lock)
        {
            var usage = _usage.GetValueOrDefault(agent) ?? new AgentUsage(agent, 0, 0, 0);
            _usage[agent] = usage with
            {
                Calls = usage.Calls + 1,
                InputTokens = usage.InputTokens + (details?.InputTokenCount ?? 0),
                OutputTokens = usage.OutputTokens + (details?.OutputTokenCount ?? 0),
            };
        }
    }

    public IReadOnlyList<AgentUsage> Snapshot()
    {
        lock (_lock)
        {
            return [.. _usage.Values.OrderBy(usage => usage.Agent, StringComparer.Ordinal)];
        }
    }
}

/// <summary>Adds each model call an agent makes to the run's usage. It sits below function calling, so every round counts.</summary>
internal sealed class UsageMeterChatClient(IChatClient inner, string agent, RunUsage usage) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        usage.Add(agent, response.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        UsageDetails? details = null;
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            foreach (var content in update.Contents.OfType<UsageContent>())
            {
                details ??= new UsageDetails();
                details.Add(content.Details);
            }

            yield return update;
        }

        usage.Add(agent, details);
    }
}
