using AgenticAi.Application;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

/// <summary>
/// The single agent's reply with no text. The local model did this at the tool-round limit: the tools were taken away,
/// but it asked for one more search anyway.
/// </summary>
public class EmptyReplyTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Answers_from_the_evidence_with_no_tools_when_the_reply_has_no_text()
    {
        var model = new AgentModel { KeepsSearching = true }.Answers("A full battery takes 4 hours to charge.");

        var parts = await AskAsync(model);

        // The function-calling client takes the tools away after the last round, and the model still asks for a search.
        Assert.Empty(model.RequestsFor("chat").Last().Options?.Tools ?? []);

        // So one final call answers from the evidence, sent as data, with no tools and no tool calls in the conversation.
        var final = Assert.Single(model.RequestsFor("answer"));
        Assert.Empty(final.Options?.Tools ?? []);
        Assert.DoesNotContain(final.Messages, message => message.Contents.Any(content => content is FunctionCallContent or FunctionResultContent));
        Assert.Contains("A full battery takes 4 hours to charge.", final.Messages[^2].Text, StringComparison.Ordinal);

        Assert.Equal("A full battery takes 4 hours to charge.", Text(parts));
        Assert.DoesNotContain(parts, part => part is NoticePart { Notice: NoticePart.EmptyReply });
        Assert.Contains("final-answer", Assert.Single(parts.OfType<UsagePart>()).Usage.Select(agent => agent.Agent));
    }

    [Fact]
    public async Task Shows_the_refusal_with_a_notice_when_the_final_call_is_empty_too()
    {
        var model = new AgentModel { KeepsSearching = true }.Answers("");

        var parts = await AskAsync(model);

        Assert.Equal("This was not found in the documents or the data.", Text(parts));
        Assert.Single(parts, part => part is NoticePart { Notice: NoticePart.EmptyReply });
    }

    [Fact]
    public async Task Makes_no_final_call_when_the_reply_has_text()
    {
        var model = new AgentModel().Answers("A full battery takes 4 hours to charge.");

        var parts = await AskAsync(model);

        Assert.Empty(model.RequestsFor("answer"));
        Assert.DoesNotContain(parts, part => part is NoticePart { Notice: NoticePart.EmptyReply });
        Assert.Equal(["chat"], Assert.Single(parts.OfType<UsagePart>()).Usage.Select(agent => agent.Agent));
    }

    private static string Text(List<ReplyPart> parts) => string.Concat(parts.OfType<TextPart>().Select(part => part.Text));

    private static async Task<List<ReplyPart>> AskAsync(AgentModel model)
    {
        var chat = new ChatUseCase(
            model, PromptProvider.Load(), ToolDescriptionProvider.Load(), new OnePassage(), new NoData(),
            Options.Create(new ModelOptions { Name = "test-model" }));
        Assert.True(Conversation.TryCreate([new(Speaker.User, "How long does a Kestrel take to charge?")], out var conversation, out _));

        var reply = await chat.ReplyAsync(TestUsers.DocumentsAndData, conversation, Cancellation);
        return await reply.Parts.ToListAsync(Cancellation);
    }

    private sealed class OnePassage : IKnowledgeSearch
    {
        public Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FoundChunk>>(
                [new("id-1", "bike-guide.pdf", "The Kestrel electric bike", 1, "A full battery takes 4 hours to charge.")]);
    }

    private sealed class NoData : IDataTools
    {
        public Task<IReadOnlyList<AIFunction>?> GetToolsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AIFunction>?>(null);
    }
}
