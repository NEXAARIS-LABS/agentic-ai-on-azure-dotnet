using System.Text;
using AgenticAi.Domain;

namespace AgenticAi.Application;

internal static class TokenBudget
{
    /// <summary>Keeps the newest messages that fit the budget. The latest message is always kept.</summary>
    public static IReadOnlyList<Message> Trim(IReadOnlyList<Message> messages, int maximumTokens)
    {
        var start = messages.Count - 1;
        var tokens = EstimateTokens(messages[start]);
        while (start > 0 && (tokens += EstimateTokens(messages[start - 1])) <= maximumTokens)
        {
            start--;
        }

        // Don't start with a reply whose question was dropped.
        while (messages[start].Speaker is Speaker.Assistant)
        {
            start++;
        }

        return [.. messages.Skip(start)];
    }

    // Each model counts tokens differently. This estimate is on the high side for English.
    private static int EstimateTokens(Message message) => (Encoding.UTF8.GetByteCount(message.Text) / 3) + 1;
}
