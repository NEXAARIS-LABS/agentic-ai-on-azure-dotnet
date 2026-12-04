using AgenticAi.Application;
using AgenticAi.Domain;

namespace AgenticAi.UnitTests;

public class TokenBudgetTests
{
    // Each message has 285 characters, which counts as 100 tokens.
    private static readonly Message[] Conversation =
    [
        new(Speaker.User, new string('a', 285)),
        new(Speaker.Assistant, new string('b', 285)),
        new(Speaker.User, new string('c', 285)),
        new(Speaker.Assistant, new string('d', 285)),
        new(Speaker.User, new string('e', 285)),
    ];

    [Theory]
    [InlineData(500, 5)]
    [InlineData(499, 3)] // The reply to the dropped question goes too.
    [InlineData(300, 3)]
    [InlineData(299, 1)]
    [InlineData(1, 1)] // The latest message is always sent.
    public void Keeps_the_newest_messages_that_fit(int maximumTokens, int kept)
    {
        Assert.Equal(Conversation[^kept..], TokenBudget.Trim(Conversation, maximumTokens, message => message.Text));
    }

    [Fact]
    public void Keeps_the_latest_message_when_it_is_a_reply()
    {
        Assert.Equal([Conversation[3]], TokenBudget.Trim(Conversation[..4], 1, message => message.Text));
    }

    [Theory]
    [InlineData(300, 3)]
    [InlineData(299, 2)]
    [InlineData(1, 1)] // The best passage is always sent.
    public void Drops_the_lowest_ranked_passages_first(int maximumTokens, int kept)
    {
        var ranked = Conversation.Take(3).Select(message => message.Text).ToList();

        Assert.Equal(ranked.Take(kept), TokenBudget.TakeWhileFits(ranked, maximumTokens, text => text));
    }
}
