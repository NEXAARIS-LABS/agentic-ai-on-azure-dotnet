using AgenticAi.Application.Tools;
using Microsoft.Extensions.Logging;

namespace AgenticAi.Application;

/// <summary>
/// What is shown when the model's reply has no text, even after it was asked once more to answer from the evidence: the
/// standard refusal, with a notice. The notice keeps it apart from a real refusal, so the verifier doesn't pass it and the
/// evaluation doesn't count it as one.
/// </summary>
internal static partial class EmptyReply
{
    public const string Text = ChatUseCase.Refusal + ".";

    public static bool IsEmpty(string? answer) => string.IsNullOrWhiteSpace(answer);

    public static IReadOnlyList<ReplyPart> Parts { get; } = [new TextPart(Text), new NoticePart(NoticePart.EmptyReply)];

    [LoggerMessage(LogLevel.Warning, "The model gave an empty reply, so the refusal is shown in its place. Path: {Path}.")]
    public static partial void Log(ILogger logger, string path);
}
