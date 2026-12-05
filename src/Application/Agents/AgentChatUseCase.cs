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
        var start = RunState.Start(runId, sessionId, question, history, data is not null);
        reply.Parts = RunAsync(start, null, data, new RunUsage([]), reply, cancellationToken);
        return reply;
    }

    /// <summary>Resumes a run from its latest checkpoint, without repeating the steps that finished. Null if there is none.</summary>
    public async Task<ChatReply?> ResumeAsync(string runId, CancellationToken cancellationToken = default)
    {
        var checkpoint = await _checkpoints.GetLatestCheckpointAsync(runId, cancellationToken);
        if (checkpoint is null)
        {
            return null;
        }

        var data = await dataTools.GetToolsAsync(cancellationToken);
        var reply = new ChatReply(isDataAvailable: data is not null) { RunId = runId };

        // The usage so far comes back with the state. Until then, this run starts counting from nothing.
        reply.Parts = RunAsync(null, checkpoint, data, new RunUsage([]), reply, cancellationToken);
        return reply;
    }

    private async IAsyncEnumerable<ReplyPart> RunAsync(
        RunState? start,
        CheckpointInfo? from,
        IReadOnlyList<AIFunction>? data,
        RunUsage usage,
        ChatReply reply,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RunPart(reply.RunId!);

        var team = new AgentTeam(client, prompts, toolDescriptions, search, data, model.Value, limits.Value, usage, reply);
        var deadline = time.GetUtcNow() + limits.Value.QuestionTimeout;
        var workflow = AgentWorkflow.Build(team, logger, deadline, time);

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
