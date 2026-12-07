using AgenticAi.Application.Agents;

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

    /// <summary>The user's role allows document search only, so the data tools weren't offered.</summary>
    public const string DataNotPermitted = "data-not-permitted";

    public const string DocumentsUnavailable = "documents-unavailable";

    /// <summary>A limit on steps, tokens or time stopped the agents early, so the answer uses what they had found.</summary>
    public const string LimitReached = "limit-reached";

    /// <summary>The model gave no answer, even from the evidence, so the refusal is shown in its place.</summary>
    public const string EmptyReply = "empty-reply";

    /// <summary>The guard judged the question to be an attack, so no model was asked.</summary>
    public const string InputBlocked = "input-blocked";

    /// <summary>The guard judged the answer harmful, so it was withdrawn and the refusal shown.</summary>
    public const string OutputWithdrawn = "output-withdrawn";

    /// <summary>The guard couldn't be reached, so what it should have checked was blocked.</summary>
    public const string GuardUnavailable = "guard-unavailable";
}

/// <summary>
/// The guard judged some retrieved text to be an attempt to instruct the model, so it was kept from the model.
/// </summary>
/// <param name="Source">The document, or the data tool, it came from.</param>
/// <param name="Count">How many passages or rows were withheld.</param>
/// <param name="Category">The guard's reason, such as "injection" or "unavailable".</param>
public sealed record WithheldPart(string Source, int Count, string? Category) : ReplyPart;

/// <summary>
/// The guard blocked the question while the model was starting, so the reply ends here: nothing the model wrote is
/// shown and no tool ran.
/// </summary>
public sealed record BlockedPart(Safety.GuardVerdict Verdict) : ReplyPart;

/// <summary>The id of an agent run, so that an interrupted reply can be resumed.</summary>
public sealed record RunPart(string RunId) : ReplyPart;

/// <summary>What an agent did, such as planning or finishing a step.</summary>
public sealed record StepPart(AgentStep Step) : ReplyPart;

/// <summary>The verifier rejected the answer, so the text so far is replaced by a new one.</summary>
public sealed record RetryPart(IReadOnlyList<Verdict> Verdicts) : ReplyPart;

/// <summary>The verifier's verdict on the final answer.</summary>
public sealed record VerdictPart(VerifierVerdict Verdict) : ReplyPart;

/// <summary>Model calls and tokens, for each agent.</summary>
public sealed record UsagePart(IReadOnlyList<AgentUsage> Usage) : ReplyPart;

/// <param name="RowCount">Rows or passages returned. Null if the call failed.</param>
/// <param name="Sources">The numbered sources the result became.</param>
/// <param name="Agent">The agent that called the tool. Null on the single-agent path.</param>
public sealed record ToolCall(
    string Name,
    IReadOnlyDictionary<string, object?> Arguments,
    int? RowCount,
    IReadOnlyList<Citation> Sources,
    string? Agent = null);
