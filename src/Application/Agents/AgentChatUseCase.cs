using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Memory;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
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
    IRunLeases leases,
    IOptions<ModelOptions> model,
    IOptions<AgentOptions> limits,
    TimeProvider time,
    ILogger<AgentChatUseCase> logger,
    IAuditLog? audit = null,
    IContentGuard? guard = null)
{
    // Checkpoints hold the run's state as JSON. Enums are written as names, so a checkpoint is readable.
    private static readonly JsonSerializerOptions CheckpointJson = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly CheckpointManager _checkpoints = CheckpointManager.CreateJson(runs, CheckpointJson);

    /// <summary>
    /// Starts a run for the user. Its parts stream as the agents work, and the user can resume it if it stops. A user who
    /// may not use the data tools is never offered them.
    /// </summary>
    public async Task<ChatReply> ReplyAsync(
        ChatUser user, string sessionId, Conversation conversation, CancellationToken cancellationToken = default)
    {
        var data = user.MayUseData ? await dataTools.GetToolsAsync(cancellationToken) : null;
        var question = conversation.Messages[^1].Text;
        var earlier = conversation.Messages.Take(conversation.Messages.Count - 1).ToList();
        var history = earlier.Count == 0
            ? earlier
            : [.. TokenBudget.Trim(earlier, model.Value.MaxHistoryTokens, message => message.Text)];

        var runId = Guid.NewGuid().ToString("N");
        var reply = new ChatReply(isDataAvailable: data is not null, isDataPermitted: user.MayUseData)
        {
            RunId = runId,
            SessionId = sessionId,
            Question = question,
        };
        var start = RunState.Start(runId, sessionId, question, history, data is not null, time.GetUtcNow() + limits.Value.QuestionTimeout)
            with
        { IsDataPermitted = user.MayUseData };
        await runs.SaveOwnerAsync(runId, user.Id, cancellationToken);
        var lease = await leases.TryTakeAsync(runId, HoldFor, cancellationToken)
            ?? throw new InvalidOperationException("The lease on a new run was already taken.");
        reply.Parts = RunAsync(start, null, data, new RunUsage([], reply), reply, user, lease, cancellationToken);
        return reply;
    }

    /// <summary>
    /// Resumes a run from its latest checkpoint, without repeating the steps that finished. The run keeps its original
    /// deadline. A run that is still executing, on this instance or another, can't be resumed. Another user's run is
    /// reported as not found, so that nobody learns whether it exists. The tools offered follow the user's role now.
    /// </summary>
    public async Task<ResumeOutcome> ResumeAsync(string runId, ChatUser user, CancellationToken cancellationToken = default)
    {
        if (await runs.FindOwnerAsync(runId, cancellationToken) != user.Id)
        {
            return new(ResumeStatus.NotFound, null);
        }

        var lease = await leases.TryTakeAsync(runId, HoldFor, cancellationToken);
        if (lease is null)
        {
            return new(ResumeStatus.Running, null);
        }

        try
        {
            var checkpoint = await _checkpoints.GetLatestCheckpointAsync(runId, cancellationToken);
            if (checkpoint is null)
            {
                await lease.DisposeAsync();
                return new(ResumeStatus.NotFound, null);
            }

            var data = user.MayUseData ? await dataTools.GetToolsAsync(cancellationToken) : null;
            var reply = new ChatReply(isDataAvailable: data is not null, isDataPermitted: user.MayUseData) { RunId = runId };

            // The usage so far comes back with the state. Until then, this run starts counting from nothing.
            reply.Parts = RunAsync(null, checkpoint, data, new RunUsage([], reply), reply, user, lease, cancellationToken);
            return new(ResumeStatus.Resumed, reply);
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    // Longer than a run can take, so that the lease outlives the run however it ends, but not for ever.
    private TimeSpan HoldFor => limits.Value.QuestionTimeout + TimeSpan.FromMinutes(1);

    private async IAsyncEnumerable<ReplyPart> RunAsync(
        RunState? start,
        CheckpointInfo? from,
        IReadOnlyList<AIFunction>? data,
        RunUsage usage,
        ChatReply reply,
        ChatUser user,
        IAsyncDisposable lease,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The lease taken when the run started or resumed is released when the reply ends, however it ends.
        await using var held = lease;
        yield return new RunPart(reply.RunId!);

        var context = new ToolContext(user, audit ?? NoAuditLog.Instance, time, guard);
        var team = new AgentTeam(client, prompts, toolDescriptions, search, data, model.Value, limits.Value, usage, reply, context);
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
