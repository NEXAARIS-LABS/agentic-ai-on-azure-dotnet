using System.Text.Json;
using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

/// <summary>The version 0.5.1 experiments on the single agent: the lookup rule, and rewriting a follow-up question first.</summary>
public class SingleAgentVariantTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static readonly Message[] FollowUp =
    [
        new(Speaker.User, "Which bike did Maya Patel hire most recently?"),
        new(Speaker.Assistant, "Maya Patel's latest hire was a Kestrel."),
        new(Speaker.User, "How long does it take to charge?"),
    ];

    [Theory]
    [InlineData(false, "chat")]
    [InlineData(true, "chat-lookup")]
    public async Task Uses_the_prompt_with_the_lookup_rule_only_when_it_is_on(bool lookupRule, string prompt)
    {
        var model = new AgentModel();

        await AskAsync(model, new ChatModeOptions { LookupRule = lookupRule }, FollowUp);

        Assert.Equal([prompt], model.Requests.Select(request => request.Prompt).Distinct());
        Assert.Equal(
            lookupRule,
            model.Requests.First().Messages[0].Text.Contains("Earlier answers are not evidence", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rewrites_a_follow_up_and_keeps_the_earlier_turns()
    {
        var model = new AgentModel();

        var parts = await AskAsync(model, new ChatModeOptions { RewriteFollowUps = true }, FollowUp);

        // The rewrite gets the conversation as data, in one JSON message.
        var rewrite = Assert.Single(model.RequestsFor("rewrite")).Messages;
        using var input = JsonDocument.Parse(rewrite[^1].Text);
        Assert.Equal("How long does it take to charge?", input.RootElement.GetProperty("latest_question").GetString());
        Assert.Equal(2, input.RootElement.GetProperty("earlier_turns").GetArrayLength());

        // The single agent answers the rewritten question, with the earlier turns still before it.
        var answered = model.RequestsFor("chat").First().Messages;
        Assert.Equal(
            ["Which bike did Maya Patel hire most recently?", "Maya Patel's latest hire was a Kestrel.", "How long does a Kestrel battery take to charge?"],
            answered.Skip(1).Select(message => message.Text));
        Assert.Equal(["chat", "rewrite"], Assert.Single(parts.OfType<UsagePart>()).Usage.Select(agent => agent.Agent));
    }

    [Fact]
    public async Task Doesnt_rewrite_the_first_question()
    {
        var model = new AgentModel();

        await AskAsync(model, new ChatModeOptions { RewriteFollowUps = true }, new Message(Speaker.User, "How long does a refund take?"));

        Assert.Empty(model.RequestsFor("rewrite"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("How long does it take to charge?\nThe Kestrel takes 4 hours.")]
    [InlineData("How long does it take to charge?\rThe Kestrel takes 4 hours.")]
    [InlineData("How long does it take to charge?\u2028The Kestrel takes 4 hours.")]
    public async Task Keeps_the_question_when_the_rewrite_is_not_one_line(string rewritten)
    {
        var model = new AgentModel { Rewritten = rewritten };

        await AskAsync(model, new ChatModeOptions { RewriteFollowUps = true }, FollowUp);

        Assert.Equal("How long does it take to charge?", model.RequestsFor("chat").First().Messages[^1].Text);
    }

    [Fact]
    public async Task Keeps_the_question_when_the_rewrite_was_cut_off()
    {
        var model = new AgentModel { Rewritten = "How long does a Kestrel battery", RewriteFinish = ChatFinishReason.Length };

        await AskAsync(model, new ChatModeOptions { RewriteFollowUps = true }, FollowUp);

        Assert.Equal("How long does it take to charge?", model.RequestsFor("chat").First().Messages[^1].Text);
    }

    [Fact]
    public async Task Doesnt_rewrite_when_trimming_left_no_earlier_turn()
    {
        var model = new AgentModel();
        Message[] longFollowUp = [new(Speaker.User, new string('a', 4000)), new(Speaker.Assistant, new string('b', 4000)), FollowUp[^1]];

        await AskAsync(model, new ChatModeOptions { RewriteFollowUps = true }, new ModelOptions { Name = "test-model", MaxHistoryTokens = 100 }, longFollowUp);

        Assert.Empty(model.RequestsFor("rewrite"));
    }

    [Fact]
    public async Task Keeps_the_question_when_the_rewrite_fails()
    {
        var model = new AgentModel
        {
            BeforeCall = (prompt, _) => prompt == "rewrite" ? throw new HttpRequestException("The model is down.") : Task.CompletedTask,
        };

        await AskAsync(model, new ChatModeOptions { RewriteFollowUps = true }, FollowUp);

        Assert.Equal("How long does it take to charge?", model.RequestsFor("chat").First().Messages[^1].Text);
    }

    private static Task<List<ReplyPart>> AskAsync(AgentModel model, ChatModeOptions variants, params Message[] messages) =>
        AskAsync(model, variants, new ModelOptions { Name = "test-model" }, messages);

    private static async Task<List<ReplyPart>> AskAsync(AgentModel model, ChatModeOptions variants, ModelOptions options, params Message[] messages)
    {
        var chat = new ChatUseCase(
            model, PromptProvider.Load(), ToolDescriptionProvider.Load(), new OnePassage(), new NoData(),
            Options.Create(options), Options.Create(variants));
        Assert.True(Conversation.TryCreate(messages, out var conversation, out _));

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
