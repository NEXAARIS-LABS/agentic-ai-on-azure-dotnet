using System.Diagnostics;
using System.Text;
using AgenticAi.Application.Tools;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.Logging;

namespace AgenticAi.Application.Agents;

/// <summary>A part of the reply, sent from inside the workflow to the page as it happens.</summary>
internal sealed class ReplyPartEvent(ReplyPart part) : WorkflowEvent(part)
{
    public ReplyPart Part => part;
}

/// <summary>
/// The multi-agent workflow: plan, then one specialist step at a time, then answer, then verify. Each executor is a
/// superstep, so a checkpoint is saved after each one, and a run that stops resumes without repeating finished steps.
/// </summary>
/// <remarks>
/// The plan is made before any document or row is read, so nothing in them can add a step or change the order.
/// </remarks>
internal static partial class AgentWorkflow
{
    public static Workflow Build(AgentTeam team, ILogger logger, TimeProvider time)
    {
        var plan = new PlanExecutor(team, logger);
        var step = new StepExecutor(team, logger, time);
        var answer = new AnswerExecutor(team, logger);
        var verify = new VerifyExecutor(team, logger, time);

        return new WorkflowBuilder(plan)
            .WithName("answer a question")
            .AddEdge<RunState>(plan, step, state => state?.NextStep is not null)
            .AddEdge<RunState>(plan, answer, state => state?.NextStep is null)
            .AddEdge<RunState>(step, step, state => state?.NextStep is not null)
            .AddEdge<RunState>(step, answer, state => state?.NextStep is null)
            .AddEdge(answer, verify)
            .AddEdge(verify, answer)
            .WithOutputFrom(verify)
            // Workflow spans hold the steps and edges, never the messages between them.
            .WithOpenTelemetry(activitySource: Telemetry)
            .Build();
    }

    private static readonly ActivitySource Telemetry = new(AgentTeam.TelemetrySource);

    /// <summary>Sends the parts the tools recorded on the reply, then the given ones, to the page.</summary>
    private static async ValueTask EmitAsync(AgentTeam team, IWorkflowContext context, params ReplyPart[] parts)
    {
        foreach (var part in team.Reply.TakeParts().Concat(parts))
        {
            await context.AddEventAsync(new ReplyPartEvent(part));
        }
    }

    private static RunState WithUsage(AgentTeam team, RunState state) =>
        state with { Usage = team.Usage.Snapshot(), Sources = team.Reply.Sources };

    private sealed class PlanExecutor(AgentTeam team, ILogger logger) : Executor<RunState, RunState>("plan")
    {
        public override async ValueTask<RunState> HandleAsync(RunState state, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            team.Restore(state);
            await EmitAsync(team, context, new StepPart(new(AgentTeam.Orchestrator, "plan", "started")));
            IReadOnlyList<PlanStep> plan;
            try
            {
                plan = await team.PlanAsync(state, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Without a plan, ask both specialists rather than not answering.
                LogPlanFailed(logger, exception);
                plan = [new(Specialist.Documents, state.Question), new(Specialist.Data, state.Question)];
            }

            var detail = plan.Count == 0 ? "no lookup needed" : string.Join(", then ", plan.Select(step => Name(step.Specialist)));
            await EmitAsync(team, context, new StepPart(new(AgentTeam.Orchestrator, "plan", "done", detail)));
            return WithUsage(team, state with { Plan = plan });
        }
    }

    private sealed class StepExecutor(AgentTeam team, ILogger logger, TimeProvider time)
        : Executor<RunState, RunState>("step")
    {
        public override async ValueTask<RunState> HandleAsync(RunState state, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            team.Restore(state);
            var step = state.NextStep!;
            var (agent, action) = step.Specialist is Specialist.Documents ? (AgentTeam.Retriever, "search") : (AgentTeam.Data, "look up");

            // A limit stops every step that is left. The answer is still written from what was found.
            var limit = team.Usage.TotalTokens >= team.Limits.MaxTokensPerQuestion ? "tokens"
                : time.GetUtcNow() >= state.Deadline ? "time"
                : null;
            if (limit is not null)
            {
                var skipped = state.Plan!.Skip(state.Steps.Count)
                    .Select((left, index) => new StepResult(state.Steps.Count + index, left.Specialist, left.Task, StepOutcome.Skipped, []))
                    .ToList();
                await EmitAsync(
                    team,
                    context,
                    [new NoticePart(NoticePart.LimitReached), .. skipped.Select(skippedStep => new StepPart(new(Name(skippedStep.Specialist), "skip", "skipped", $"{limit} limit")))]);
                return WithUsage(team, state with { Steps = [.. state.Steps, .. skipped], StoppedBy = limit });
            }

            if (step.Specialist is Specialist.Data && !state.IsDataAvailable)
            {
                await EmitAsync(team, context, new StepPart(new(agent, action, "skipped", state.IsDataPermitted ? "data unavailable" : "not permitted")));
                return WithUsage(team, state with { Steps = [.. state.Steps, new(state.Steps.Count, step.Specialist, step.Task, StepOutcome.Skipped, [])] });
            }

            await EmitAsync(team, context, new StepPart(new(agent, action, "started", step.Task)));
            var outcome = StepOutcome.Done;
            using (var stepTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                var left = state.Deadline - time.GetUtcNow();
                stepTimeout.CancelAfter(left < team.Limits.StepTimeout ? left : team.Limits.StepTimeout);
                try
                {
                    await team.RunSpecialistAsync(step, state, stepTimeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    outcome = StepOutcome.TimedOut;
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    LogStepFailed(logger, agent, exception);
                    outcome = StepOutcome.Failed;
                }
            }

            var calls = team.Reply.TakeParts().ToList();
            var toolCalls = calls.OfType<ToolPart>().Select(part => part.Call).ToList();
            if (outcome is StepOutcome.Done && toolCalls.Count > 0 && toolCalls.All(call => call.RowCount is null))
            {
                outcome = StepOutcome.Failed;
            }

            List<ReplyPart> parts = [.. calls];
            if (outcome is not StepOutcome.Done)
            {
                // The other specialists still run, and the page says which part was unavailable.
                if (step.Specialist is Specialist.Documents)
                {
                    parts.Add(new NoticePart(NoticePart.DocumentsUnavailable));
                }
                else
                {
                    team.Reply.MarkDataUnavailable();
                    parts.AddRange(team.Reply.TakeParts());
                }
            }

            parts.Add(new StepPart(new(agent, action, Status(outcome), Found(toolCalls))));
            await EmitAsync(team, context, [.. parts]);
            return WithUsage(team, state with
            {
                Steps = [.. state.Steps, new(state.Steps.Count, step.Specialist, step.Task, outcome, toolCalls)],
            });
        }

        private static string Found(List<ToolCall> calls) =>
            calls.Count == 0 ? "no tool calls" : string.Join("; ", calls.Select(Describe));

        private static string Describe(ToolCall call) => call.RowCount switch
        {
            null => $"{call.Name} failed",
            var found when call.Name == DocumentSearchTool.Name => $"{call.Name}, {found} {(found == 1 ? "passage" : "passages")}",
            var found => $"{call.Name}, {found} {(found == 1 ? "row" : "rows")}",
        };
    }

    private sealed class AnswerExecutor(AgentTeam team, ILogger logger) : Executor<RunState, RunState>("answer")
    {
        public override async ValueTask<RunState> HandleAsync(RunState state, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            team.Restore(state);
            var attempt = state.Attempts + 1;
            if (attempt > 1)
            {
                await EmitAsync(team, context, new RetryPart(state.Rejected ?? []));
            }

            await EmitAsync(team, context, new StepPart(new(AgentTeam.Orchestrator, "answer", "started", attempt > 1 ? "second attempt" : null)));
            team.Reply.AnswerShown = true;
            var answer = new StringBuilder();
            await foreach (var text in team.AnswerAsync(state, cancellationToken))
            {
                answer.Append(text);
                await context.AddEventAsync(new ReplyPartEvent(new TextPart(text)), cancellationToken);
            }

            // An empty answer is shown as the refusal, with a notice, and the verifier won't check it.
            var isEmpty = EmptyReply.IsEmpty(answer.ToString());
            if (isEmpty)
            {
                EmptyReply.Log(logger, "multi-agent");
                await EmitAsync(team, context, [.. EmptyReply.Parts]);
            }

            await EmitAsync(team, context, new StepPart(new(AgentTeam.Orchestrator, "answer", "done")));
            return WithUsage(team, state with { Answer = isEmpty ? EmptyReply.Text : answer.ToString(), Attempts = attempt, IsEmptyReply = isEmpty });
        }
    }

    private sealed class VerifyExecutor(AgentTeam team, ILogger logger, TimeProvider time)
        : Executor<RunState>("verify")
    {
        // Sends the state back to the answer for a retry, or yields it as the run's output.
        protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
            base.ConfigureProtocol(protocolBuilder).SendsMessage<RunState>().YieldsOutput<RunState>();

        public override async ValueTask HandleAsync(RunState state, IWorkflowContext context, CancellationToken cancellationToken = default)
        {
            team.Restore(state);

            // A run that stopped during the check resumes here, so the page hasn't seen this answer yet.
            if (!team.Reply.AnswerShown && state.Answer is { Length: > 0 } saved)
            {
                team.Reply.AnswerShown = true;
                await EmitAsync(team, context, state.IsEmptyReply ? [.. EmptyReply.Parts] : [new TextPart(saved)]);
            }

            var isEmpty = state.IsEmptyReply || EmptyReply.IsEmpty(state.Answer);
            var statements = isEmpty ? [] : AnswerVerifier.Statements(state.Answer ?? "");
            IReadOnlyList<Verdict> verdicts = [];
            var isChecked = !isEmpty;
            if (statements.Count > 0)
            {
                await EmitAsync(team, context, new StepPart(new(AgentTeam.Verifier, "verify", "started")));
                try
                {
                    verdicts = await team.VerifyAsync(state, statements, cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // The answer is still shown, with a note that it wasn't verified.
                    LogVerifyFailed(logger, exception);
                    isChecked = false;
                }
            }

            var rejected = verdicts.Where(verdict => verdict.Kind is not VerdictKind.Supported).ToList();
            var canRetry = state.Attempts < 2
                && team.Usage.TotalTokens < team.Limits.MaxTokensPerQuestion
                && time.GetUtcNow() < state.Deadline;
            if (rejected.Count > 0 && canRetry)
            {
                // One retry, with the reasons. If the second answer fails too, it is shown flagged.
                await EmitAsync(team, context, new StepPart(new(AgentTeam.Verifier, "verify", "rejected", $"{rejected.Count} of {verdicts.Count} statements")));
                await context.SendMessageAsync(WithUsage(team, state with { Rejected = rejected }), "answer", cancellationToken);
                return;
            }

            var verdict = new VerifierVerdict(isChecked, rejected.Count > 0, state.Attempts, verdicts);
            var status = !isChecked ? "failed" : rejected.Count > 0 ? "flagged" : "done";
            var final = WithUsage(team, state with { Verdict = verdict });
            await EmitAsync(
                team,
                context,
                new StepPart(new(AgentTeam.Verifier, "verify", status, isEmpty ? "empty reply, not checked" : statements.Count == 0 ? "nothing to check" : $"{verdicts.Count - rejected.Count} of {verdicts.Count} statements supported")),
                new VerdictPart(verdict),
                new UsagePart(final.Usage));
            await context.YieldOutputAsync(final, cancellationToken);
        }
    }

    private static string Name(Specialist specialist) =>
        specialist is Specialist.Documents ? AgentTeam.Retriever : AgentTeam.Data;

    private static string Status(StepOutcome outcome) => outcome switch
    {
        StepOutcome.Done => "done",
        StepOutcome.TimedOut => "timed out",
        StepOutcome.Skipped => "skipped",
        _ => "failed",
    };

    [LoggerMessage(LogLevel.Warning, "The orchestrator couldn't plan, so both specialists will be asked.")]
    private static partial void LogPlanFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Warning, "The {Agent} agent failed. The other agents go on without it.")]
    private static partial void LogStepFailed(ILogger logger, string agent, Exception exception);

    [LoggerMessage(LogLevel.Warning, "The verifier couldn't check the answer, so it is shown as not verified.")]
    private static partial void LogVerifyFailed(ILogger logger, Exception exception);
}
