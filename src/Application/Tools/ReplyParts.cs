namespace AgenticAi.Application.Tools;

/// <summary>Part of a streamed reply.</summary>
public abstract record ReplyPart;

/// <summary>A piece of the answer.</summary>
public sealed record TextPart(string Text) : ReplyPart;

/// <summary>A tool the model called. The person who asked may see its arguments and rows.</summary>
public sealed record ToolPart(ToolCall Call) : ReplyPart;

/// <summary>Something the person should know, such as that the data is unavailable.</summary>
public sealed record NoticePart(string Notice) : ReplyPart
{
    public const string DataUnavailable = "data-unavailable";
}

/// <param name="RowCount">Rows or passages returned. Null if the call failed.</param>
/// <param name="Sources">The numbered sources the result became.</param>
public sealed record ToolCall(
    string Name,
    IReadOnlyDictionary<string, object?> Arguments,
    int? RowCount,
    IReadOnlyList<Citation> Sources);
