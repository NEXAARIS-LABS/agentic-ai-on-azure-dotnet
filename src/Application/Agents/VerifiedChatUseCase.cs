using System.Runtime.CompilerServices;
using System.Text;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application.Agents;

/// <summary>
/// The single agent, followed by the verifier as a check step. It answers whether the verifier needs the multi-agent
/// path at all. The rule is the same as on that path: a rejected answer is written once more from the same evidence,
/// with the answer prompt and the reasons, and checked again. If it still fails, it is shown flagged.
/// </summary>
/// <param name="client">The model, without function calling.</param>
public sealed partial class VerifiedChatUseCase(
    ChatUseCase singleAgent,
    IChatClient client,
    IPromptProvider prompts,
    IToolDescriptions toolDescriptions,
    IKnowledgeSearch search,
    IOptions<ModelOptions> model,
    IOptions<AgentOptions> limits,
    ILogger<VerifiedChatUseCase> logger)
{
    public async Task<ChatReply> ReplyAsync(ChatUser user, Conversation conversation, CancellationToken cancellationToken = default)
    {
        var reply = await singleAgent.ReplyAsync(user, conversation, cancellationToken);
        var answered = reply.Parts;
        reply.Parts = CheckAsync(answered, reply, user, conversation, cancellationToken);
        return reply;
    }

    private async IAsyncEnumerable<ReplyPart> CheckAsync(
        IAsyncEnumerable<ReplyPart> answered,
        ChatReply reply,
        ChatUser user,
        Conversation conversation,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var empty = false;
        IReadOnlyList<AgentUsage> singleUsage = [];
        await foreach (var part in answered.WithCancellation(cancellationToken))
        {
            switch (part)
            {
                case NoticePart { Notice: NoticePart.EmptyReply }:
                    empty = true;
                    yield return part;
                    break;
                // Held back, so the usage at the end covers the check as well.
                case UsagePart counted:
                    singleUsage = counted.Usage;
                    break;
                case TextPart words:
                    text.Append(words.Text);
                    yield return part;
                    break;
                default:
                    yield return part;
                    break;
            }
        }

        var usage = new RunUsage(singleUsage, reply);
        var earlier = conversation.Messages.Take(conversation.Messages.Count - 1).ToList();
        var history = earlier.Count == 0 ? earlier : [.. TokenBudget.Trim(earlier, model.Value.MaxHistoryTokens, message => message.Text)];
        var state = RunState.Start("", "", conversation.Messages[^1].Text, history, reply.IsDataAvailable, DateTimeOffset.MaxValue) with
        {
            Sources = reply.Sources,
            Answer = text.ToString(),
            Attempts = 1,
        };
        // The verifier calls no tools, so nothing is audited here.
        var team = new AgentTeam(
            client, prompts, toolDescriptions, search, null, model.Value, limits.Value, usage, reply, new ToolContext(user, NoAuditLog.Instance, TimeProvider.System));

        // An empty reply, shown as the refusal, is never checked, so it can't pass as verified.
        if (empty || EmptyReply.IsEmpty(state.Answer))
        {
            yield return new StepPart(new(AgentTeam.Verifier, "verify", "failed", "empty reply, not checked"));
            yield return new VerdictPart(new VerifierVerdict(false, false, 1, []));
            yield return new UsagePart(usage.Snapshot());
            yield break;
        }

        yield return new StepPart(new(AgentTeam.Verifier, "verify", "started"));
        var (verdicts, isChecked) = await VerifyAsync(team, state, cancellationToken);
        var rejected = verdicts.Where(verdict => verdict.Kind is not VerdictKind.Supported).ToList();
        if (rejected.Count > 0 && usage.TotalTokens < limits.Value.MaxTokensPerQuestion)
        {
            yield return new StepPart(new(AgentTeam.Verifier, "verify", "rejected", $"{rejected.Count} of {verdicts.Count} statements"));
            yield return new RetryPart(rejected);
            yield return new StepPart(new(AgentTeam.Orchestrator, "answer", "started", "second attempt"));
            state = state with { Rejected = rejected };
            var second = new StringBuilder();
            await foreach (var words in team.AnswerAsync(state, cancellationToken))
            {
                second.Append(words);
                yield return new TextPart(words);
            }

            yield return new StepPart(new(AgentTeam.Orchestrator, "answer", "done", "second attempt"));
            state = state with { Answer = second.ToString(), Attempts = 2 };

            // The quote check goes on from the evidence the second answer was written from.
            reply.Messages = AgentTeam.EvidenceMessages(state);
            if (EmptyReply.IsEmpty(state.Answer))
            {
                EmptyReply.Log(logger, "single agent, then the verifier");
                foreach (var part in EmptyReply.Parts)
                {
                    yield return part;
                }

                yield return new StepPart(new(AgentTeam.Verifier, "verify", "failed", "empty reply, not checked"));
                yield return new VerdictPart(new VerifierVerdict(false, false, state.Attempts, []));
                yield return new UsagePart(usage.Snapshot());
                yield break;
            }

            yield return new StepPart(new(AgentTeam.Verifier, "verify", "started"));
            (verdicts, isChecked) = await VerifyAsync(team, state, cancellationToken);
            rejected = [.. verdicts.Where(verdict => verdict.Kind is not VerdictKind.Supported)];
        }

        var verdict = new VerifierVerdict(isChecked, rejected.Count > 0, state.Attempts, verdicts);
        var status = !isChecked ? "failed" : rejected.Count > 0 ? "flagged" : "done";
        yield return new StepPart(new(AgentTeam.Verifier, "verify", status, verdicts.Count == 0 ? "nothing to check" : $"{verdicts.Count - rejected.Count} of {verdicts.Count} statements supported"));
        yield return new VerdictPart(verdict);
        yield return new UsagePart(usage.Snapshot());
    }

    private async Task<(IReadOnlyList<Verdict> Verdicts, bool Checked)> VerifyAsync(AgentTeam team, RunState state, CancellationToken cancellationToken)
    {
        var statements = AnswerVerifier.Statements(state.Answer ?? "");
        if (statements.Count == 0)
        {
            return ([], true);
        }

        try
        {
            return (await team.VerifyAsync(state, statements, cancellationToken), true);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The answer is still shown, with a note that it wasn't verified.
            LogVerifyFailed(logger, exception);
            return ([], false);
        }
    }

    [LoggerMessage(LogLevel.Warning, "The verifier couldn't check the single agent's answer, so it is shown as not verified.")]
    private static partial void LogVerifyFailed(ILogger logger, Exception exception);
}
