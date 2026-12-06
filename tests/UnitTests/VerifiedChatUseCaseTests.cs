using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

/// <summary>The single agent followed by the verifier: the third path in the evaluation.</summary>
public class VerifiedChatUseCaseTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Checks_the_single_agents_answer_and_accepts_it_when_it_is_supported()
    {
        var model = new AgentModel().Answers("Refunds take 5 working days.");

        var (_, parts) = await AskAsync(model);

        Assert.Empty(parts.OfType<RetryPart>());
        var verdict = Assert.Single(parts.OfType<VerdictPart>()).Verdict;
        Assert.False(verdict.Flagged);
        Assert.Equal(1, verdict.Attempts);
        Assert.Single(model.RequestsFor("verifier"));
        Assert.Empty(model.RequestsFor("answer"));
        Assert.Equal(["chat", "verifier"], Assert.Single(parts.OfType<UsagePart>()).Usage.Select(agent => agent.Agent));
    }

    [Fact]
    public async Task Writes_a_rejected_answer_once_more_from_the_same_evidence_then_flags_it()
    {
        var model = new AgentModel()
            .Answers("Refunds take 10 working days.", "Refunds take 12 working days.")
            .Verdicts(["wrong_figure"], ["wrong_figure"]);

        var (reply, parts) = await AskAsync(model);

        Assert.Single(parts.OfType<RetryPart>());
        Assert.Equal(2, model.RequestsFor("verifier").Count());

        // The second answer comes from the answer prompt, with the single agent's passages and the reasons, as data.
        var rewrite = Assert.Single(model.RequestsFor("answer")).Messages;
        Assert.Contains("refunds.md", rewrite[^2].Text, StringComparison.Ordinal);
        Assert.Contains("rejected_statements", rewrite[^2].Text, StringComparison.Ordinal);
        Assert.Equal("Refunds take 12 working days.", string.Concat(parts.OfType<TextPart>().SkipWhile(part => part.Text != "Refunds take 12 working days.").Select(part => part.Text)));

        var verdict = Assert.Single(parts.OfType<VerdictPart>()).Verdict;
        Assert.True(verdict.Flagged);
        Assert.Equal(2, verdict.Attempts);
        Assert.Equal(["chat", "orchestrator", "verifier"], Assert.Single(parts.OfType<UsagePart>()).Usage.Select(agent => agent.Agent));
        Assert.Equal("refunds.md", reply.Sources[0].Source);
    }

    [Fact]
    public async Task Reports_an_empty_reply_as_not_checked_and_never_calls_the_verifier()
    {
        var model = new AgentModel { KeepsSearching = true }.Answers("");

        var (_, parts) = await AskAsync(model);

        Assert.Empty(model.RequestsFor("verifier"));
        Assert.Contains(parts, part => part is NoticePart { Notice: NoticePart.EmptyReply });
        var verdict = Assert.Single(parts.OfType<VerdictPart>()).Verdict;
        Assert.False(verdict.Checked);
        Assert.False(verdict.Flagged);
        Assert.Contains(parts, part => part is StepPart { Step: { Agent: "verifier", Status: "failed", Detail: "empty reply, not checked" } });
    }

    [Fact]
    public async Task Reports_an_empty_second_answer_as_not_checked()
    {
        var model = new AgentModel().Answers("Refunds take 10 working days.", "").Verdicts(["wrong_figure"]);

        var (_, parts) = await AskAsync(model);

        Assert.Single(model.RequestsFor("verifier"));
        Assert.Equal("This was not found in the documents or the data.", string.Concat(parts.OfType<TextPart>().SkipWhile(part => part.Text != "This was not found in the documents or the data.").Select(part => part.Text)));
        Assert.Contains(parts, part => part is NoticePart { Notice: NoticePart.EmptyReply });
        Assert.False(Assert.Single(parts.OfType<VerdictPart>()).Verdict.Checked);
    }

    private static async Task<(ChatReply Reply, List<ReplyPart> Parts)> AskAsync(AgentModel model)
    {
        var options = Options.Create(new ModelOptions { Name = "test-model" });
        var search = new OnePassage();
        var single = new ChatUseCase(model, PromptProvider.Load(), ToolDescriptionProvider.Load(), search, new NoData(), options);
        var verified = new VerifiedChatUseCase(
            single, model, PromptProvider.Load(), ToolDescriptionProvider.Load(), search, options,
            Options.Create(new AgentOptions()), NullLogger<VerifiedChatUseCase>.Instance);
        Assert.True(Conversation.TryCreate([new(Speaker.User, "How long does a refund take?")], out var conversation, out _));

        var reply = await verified.ReplyAsync(TestUsers.DocumentsAndData, conversation, Cancellation);
        return (reply, await reply.Parts.ToListAsync(Cancellation));
    }

    private sealed class OnePassage : IKnowledgeSearch
    {
        public Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FoundChunk>>(
                [new("id-1", "refunds.md", "How refunds are paid", null, "Refunds go back to the original card within 5 working days.")]);
    }

    private sealed class NoData : IDataTools
    {
        public Task<IReadOnlyList<AIFunction>?> GetToolsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AIFunction>?>(null);
    }
}
