using System.Diagnostics.CodeAnalysis;

namespace AgenticAi.Domain;

/// <summary>Who wrote a message. System instructions are not part of a conversation.</summary>
public enum Speaker
{
    User,
    Assistant,
}

public sealed record Message(Speaker Speaker, string Text);

/// <summary>A valid conversation.</summary>
public sealed class Conversation
{
    /// <summary>Applies to the latest message. Older ones are trimmed to fit the model.</summary>
    public const int MaximumMessageLength = 8_000;

    private Conversation(IReadOnlyList<Message> messages) => Messages = messages;

    public IReadOnlyList<Message> Messages { get; }

    /// <param name="awaitingReply">True if the user must have the last word, so that there is something to answer.</param>
    public static bool TryCreate(
        IReadOnlyList<Message> messages,
        [NotNullWhen(true)] out Conversation? conversation,
        [NotNullWhen(false)] out string? error,
        bool awaitingReply = true)
    {
        error = messages switch
        {
            [] => "The conversation is empty.",
            _ when messages.Any(message => string.IsNullOrWhiteSpace(message?.Text)) => "A message has no text.",
            [.., { Speaker: not Speaker.User }] when awaitingReply => "The last message must come from the user.",
            [.., { Text.Length: > MaximumMessageLength }] =>
                $"The message is longer than {MaximumMessageLength} characters.",
            _ => null,
        };

        conversation = error is null ? new Conversation(messages) : null;
        return error is null;
    }
}
