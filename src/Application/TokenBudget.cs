using System.Text;
using AgenticAi.Domain;

namespace AgenticAi.Application;

internal static class TokenBudget
{
    /// <summary>Keeps the newest messages that fit the budget. The latest message is always kept.</summary>
    /// <param name="write">Turns a message into the text that is sent to the model.</param>
    public static IReadOnlyList<Message> Trim(
        IReadOnlyList<Message> messages, int maximumTokens, Func<Message, string> write)
    {
        var start = messages.Count - 1;
        var tokens = EstimateTokens(write(messages[start]));
        while (start > 0 && (tokens += EstimateTokens(write(messages[start - 1]))) <= maximumTokens)
        {
            start--;
        }

        // Don't start with a reply whose question was dropped.
        while (start < messages.Count - 1 && messages[start].Speaker is Speaker.Assistant)
        {
            start++;
        }

        return [.. messages.Skip(start)];
    }

    // Each model counts tokens differently. This estimate is on the high side for English,
    // and adds 5 for the markers that models put around each message.
    private static int EstimateTokens(string text) => (Encoding.UTF8.GetByteCount(text) / 3) + 5;
}
