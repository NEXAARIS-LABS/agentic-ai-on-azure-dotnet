using System.Diagnostics.CodeAnalysis;

namespace AgenticAi.Domain;

/// <summary>Who wrote a message. System instructions are not part of a conversation.</summary>
public enum Speaker
{
    User,
    Assistant,
}

public sealed record Message(Speaker Speaker, string Text);

/// <summary>A conversation that is ready for a reply.</summary>
public sealed class Conversation
{
    /// <summary>Applies to the latest message. Older ones are trimmed to fit the model.</summary>
    public const int MaximumMessageLength = 8_000;

    private Conversation(IReadOnlyList<Message> messages) => Messages = messages;

    public IReadOnlyList<Message> Messages { get; }

    public static bool TryCreate(
        IReadOnlyList<Message> messages,
        [NotNullWhen(true)] out Conversation? conversation,
        [NotNullWhen(false)] out string? error)
    {
        error = messages switch
        {
            [] => "The conversation is empty.",
            _ when messages.Any(message => string.IsNullOrWhiteSpace(message?.Text)) => "A message has no text.",
            [.., { Speaker: not Speaker.User }] => "The last message must come from the user.",
            [.., { Text.Length: > MaximumMessageLength }] =>
                $"The message is longer than {MaximumMessageLength} characters.",
            _ => null,
        };

        conversation = error is null ? new Conversation(messages) : null;
        return error is null;
    }
}
