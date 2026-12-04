using AgenticAi.Application;
using AgenticAi.Application.Prompts;
using AgenticAi.Domain;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

public class ChatUseCaseTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Streams_the_reply_using_the_prompt_and_its_settings()
    {
        var client = new FakeChatClient(_ => FakeChatClient.Reply("Good", "", " morning"));

        var reply = await ReplyAsync(client, new ModelOptions { Name = "test-model" });

        Assert.Equal(["Good", " morning"], reply);
        Assert.Equal([ChatRole.System, ChatRole.User], client.Messages.Select(message => message.Role));
        Assert.Equal("test-model", client.Options?.ModelId);
        Assert.NotNull(client.Options?.Temperature);
        Assert.NotNull(client.Options?.TopP);
        Assert.NotNull(client.Options?.MaxOutputTokens);
        Assert.Equal("chat", client.Options?.AdditionalProperties?[Prompt.IdKey]);
    }

    [Fact]
    public async Task Leaves_out_sampling_settings_for_models_that_reject_them()
    {
        var client = new FakeChatClient(_ => FakeChatClient.Reply("Hello"));

        await ReplyAsync(client, new ModelOptions { Name = "test-model", AcceptsSampling = false });

        Assert.Null(client.Options?.Temperature);
        Assert.Null(client.Options?.TopP);
        Assert.NotNull(client.Options?.MaxOutputTokens);
    }

    [Fact]
    public async Task Leaves_out_history_that_exceeds_the_budget()
    {
        var client = new FakeChatClient(_ => FakeChatClient.Reply("Hello"));

        await ReplyAsync(
            client,
            new ModelOptions { Name = "test-model", MaxHistoryTokens = 10 },
            new(Speaker.User, new string('a', 100)),
            new(Speaker.Assistant, "Hi"));

        Assert.Equal(["Hello"], client.Messages.Skip(1).Select(message => message.Text));
    }

    private static async Task<List<string>> ReplyAsync(
        FakeChatClient client, ModelOptions options, params Message[] history)
    {
        var chat = new ChatUseCase(client, PromptProvider.Load(), Options.Create(options), TimeProvider.System);
        Assert.True(Conversation.TryCreate([.. history, new(Speaker.User, "Hello")], out var conversation, out _));
        return await chat.StreamReplyAsync(conversation, Cancellation).ToListAsync(Cancellation);
    }
}
