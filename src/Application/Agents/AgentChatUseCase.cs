using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Memory;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application.Agents;

/// <summary>Answers a question with the multi-agent workflow, saving a checkpoint after each step.</summary>
/// <param name="client">The model without function calling. See <see cref="AgentTeam"/>.</param>
public sealed class AgentChatUseCase(
    IChatClient client,
    IPromptProvider prompts,
    IToolDescriptions toolDescriptions,
    IKnowledgeSearch search,
    IDataTools dataTools,
    IRunStore runs,
    IOptions<ModelOptions> model,
    IOptions<AgentOptions> limits,
    TimeProvider time,
    ILogger<AgentChatUseCase> logger)
{
    // Checkpoints hold the run's state as JSON. Enums are written as names, so a checkpoint is readable.
    private static readonly JsonSerializerOptions CheckpointJson = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly CheckpointManager _checkpoints = CheckpointManager.CreateJson(runs, CheckpointJson);

    // The runs executing in this API, so that a run isn't resumed while it is still going. Within one instance only:
    // running several instances needs a lease in Cosmos DB, which stage 6 adds with the deployment.
    private readonly ConcurrentDictionary<string, byte> _running = new();

    /// <summary>Starts a run. Its parts stream as the agents work, and it can be resumed if it stops.</summary>
    public async Task<ChatReply> ReplyAsync(string sessionId, Conversation conversation, CancellationToken cancellationToken = default)
    {
        var data = await dataTools.GetToolsAsync(cancellationToken);
        var question = conversation.Messages[^1].Text;
        var earlier = conversation.Messages.Take(conversation.Messages.Count - 1).ToList();
        var history = earlier.Count == 0
            ? earlier
            : [.. TokenBudget.Trim(earlier, model.Value.MaxHistoryTokens, message => message.Text)];

        var runId = Guid.NewGuid().ToString("N");
        var reply = new ChatReply(isDataAvailable: data is not null) { RunId = runId, SessionId = sessionId, Question = question };
        var start = RunState.Start(runId, sessionId, question, history, data is not null, time.GetUtcNow() + limits.Value.QuestionTimeout);
        _running.TryAdd(runId, 0);
        reply.Parts = RunAsync(start, null, data, new RunUsage([]), reply, cancellationToken);
        return reply;
    }

    /// <summary>
    /// Resumes a run from its latest checkpoint, without repeating the steps that finished. The run keeps its original
    /// deadline. A run that is still executing can't be resumed.
    /// </summary>
    public async Task<ResumeOutcome> ResumeAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (!_running.TryAdd(runId, 0))
        {
            return new(ResumeStatus.Running, null);
        }

        try
        {
            var checkpoint = await _checkpoints.GetLatestCheckpointAsync(runId, cancellationToken);
            if (checkpoint is null)
            {
                _running.TryRemove(runId, out _);
                return new(ResumeStatus.NotFound, null);
            }

            var data = await dataTools.GetToolsAsync(cancellationToken);
            var reply = new ChatReply(isDataAvailable: data is not null) { RunId = runId };

            // The usage so far comes back with the state. Until then, this run starts counting from nothing.
            reply.Parts = RunAsync(null, checkpoint, data, new RunUsage([]), reply, cancellationToken);
            return new(ResumeStatus.Resumed, reply);
        }
        catch
        {
            _running.TryRemove(runId, out _);
            throw;
        }
    }

    private async IAsyncEnumerable<ReplyPart> RunAsync(
        RunState? start,
        CheckpointInfo? from,
        IReadOnlyList<AIFunction>? data,
        RunUsage usage,
        ChatReply reply,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The lease taken when the run started or resumed is released when the reply ends, however it ends.
        using var lease = new Lease(_running, reply.RunId!);
        yield return new RunPart(reply.RunId!);

        var team = new AgentTeam(client, prompts, toolDescriptions, search, data, model.Value, limits.Value, usage, reply);
        var workflow = AgentWorkflow.Build(team, logger, time);

        await using var run = from is null
            ? await InProcessExecution.RunStreamingAsync(workflow, start!, _checkpoints, start!.RunId, cancellationToken)
            : await InProcessExecution.ResumeStreamingAsync(workflow, from, _checkpoints, cancellationToken);

        RunState? final = null;
        await foreach (var item in run.WatchStreamAsync(cancellationToken))
        {
            switch (item)
            {
                case ReplyPartEvent part:
                    yield return part.Part;
                    break;
                case WorkflowOutputEvent output when output.Data is RunState state:
                    final = state;
                    break;
                case ExecutorFailedEvent failed:
                    throw new InvalidOperationException($"The {failed.ExecutorId} step failed.", failed.Data);
                case WorkflowErrorEvent error:
                    throw new InvalidOperationException("The agents stopped with an error.", error.Exception);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        foreach (var part in reply.TakeParts())
        {
            yield return part;
        }

        if (final is null)
        {
            throw new InvalidOperationException("The agents stopped without an answer.");
        }

        // What the quote check and the conversation memory need once the parts have been sent.
        reply.RestoreFrom(final);
        reply.Messages = AgentTeam.EvidenceMessages(final);
        reply.Question = final.Question;
        reply.SessionId = final.SessionId;
        reply.IsComplete = true;
    }

    private sealed class Lease(ConcurrentDictionary<string, byte> running, string runId) : IDisposable
    {
        public void Dispose() => running.TryRemove(runId, out _);
    }
}

public enum ResumeStatus
{
    Resumed,
    NotFound,

    /// <summary>The run is still executing, so resuming it would repeat its work.</summary>
    Running,
}

/// <param name="Reply">The resumed reply, when the status is <see cref="ResumeStatus.Resumed"/>.</param>
public sealed record ResumeOutcome(ResumeStatus Status, ChatReply? Reply);
