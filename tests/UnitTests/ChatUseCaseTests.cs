using AgenticAi.Application;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

public class ChatUseCaseTests
{
    [Fact]
    public async Task Streams_the_reply_using_the_system_prompt_and_settings()
    {
        var client = new FakeChatClient(_ => FakeChatClient.Reply("Good", "", " morning"));
        var settings = new ModelOptions { Name = "test-model", Temperature = 0.5f, MaxOutputTokens = 50 };
        var chat = new ChatUseCase(client, Options.Create(settings));
        Assert.True(Conversation.TryCreate([new Message(Speaker.User, "Hello")], out var conversation, out _));

        var reply = await chat.StreamReplyAsync(conversation, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Good", " morning"], reply);
        Assert.Equal([ChatRole.System, ChatRole.User], client.Messages.Select(message => message.Role));
        Assert.NotEmpty(client.Messages[0].Text);
        Assert.Equal("test-model", client.Options?.ModelId);
        Assert.Equal(0.5f, client.Options?.Temperature);
        Assert.Null(client.Options?.TopP);
        Assert.Equal(50, client.Options?.MaxOutputTokens);
    }
}
