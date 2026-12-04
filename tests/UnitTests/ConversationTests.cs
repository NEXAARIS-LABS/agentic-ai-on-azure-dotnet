using AgenticAi.Domain;

namespace AgenticAi.UnitTests;

public class ConversationTests
{
    private static readonly Message Question = new(Speaker.User, "Hello");
    private static readonly Message Answer = new(Speaker.Assistant, "Hi");

    public static TheoryData<Message[]> Invalid => new(
        Array.Empty<Message>(),
        new[] { Question, Answer },
        new[] { new Message(Speaker.User, " ") },
        new Message[] { null! },
        new[] { new Message(Speaker.User, new string('a', Conversation.MaximumMessageLength + 1)) });

    [Fact]
    public void Accepts_a_conversation_that_ends_with_the_user()
    {
        Assert.True(Conversation.TryCreate([Question, Answer, Question], out var conversation, out _));
        Assert.Equal(3, conversation.Messages.Count);
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Rejects_an_invalid_conversation(Message[] messages)
    {
        Assert.False(Conversation.TryCreate(messages, out _, out var error));
        Assert.NotEmpty(error);
    }
}
