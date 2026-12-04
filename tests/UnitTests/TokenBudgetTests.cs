using AgenticAi.Application;
using AgenticAi.Domain;

namespace AgenticAi.UnitTests;

public class TokenBudgetTests
{
    // Each message has 297 characters, which counts as 100 tokens.
    private static readonly Message[] Conversation =
    [
        new(Speaker.User, new string('a', 297)),
        new(Speaker.Assistant, new string('b', 297)),
        new(Speaker.User, new string('c', 297)),
        new(Speaker.Assistant, new string('d', 297)),
        new(Speaker.User, new string('e', 297)),
    ];

    [Theory]
    [InlineData(500, 5)]
    [InlineData(499, 3)] // The reply to the dropped question goes too.
    [InlineData(300, 3)]
    [InlineData(299, 1)]
    [InlineData(1, 1)] // The latest message is always sent.
    public void Keeps_the_newest_messages_that_fit(int maximumTokens, int kept)
    {
        Assert.Equal(Conversation[^kept..], TokenBudget.Trim(Conversation, maximumTokens));
    }
}
