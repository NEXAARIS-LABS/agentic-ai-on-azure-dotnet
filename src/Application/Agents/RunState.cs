using System.Text.Json.Serialization;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;

namespace AgenticAi.Application.Agents;

/// <summary>The specialists that the orchestrator can hand work to.</summary>
public enum Specialist
{
    /// <summary>The retriever, which can only search the documents.</summary>
    Documents,

    /// <summary>The data agent, which can only call the data tools.</summary>
    Data,
}

/// <summary>A step of the orchestrator's plan: which specialist, and what to ask it.</summary>
public sealed record PlanStep(Specialist Specialist, string Task);

public enum StepOutcome
{
    Done,
    Failed,
    TimedOut,
    Skipped,
}

/// <summary>A step that has finished, with the tool calls the specialist made.</summary>
public sealed record StepResult(int Index, Specialist Specialist, string Task, StepOutcome Outcome, IReadOnlyList<ToolCall> Calls);

/// <summary>What an agent did, as the page shows it. Never holds the question, the answer or tool results.</summary>
/// <param name="Agent">orchestrator, retriever, data or verifier.</param>
/// <param name="Action">plan, search, look up, answer or verify.</param>
/// <param name="Status">started, done, failed, timed out or skipped.</param>
/// <param name="Detail">A short note, such as which specialists the plan uses.</param>
public sealed record AgentStep(string Agent, string Action, string Status, string? Detail = null);

public enum VerdictKind
{
    Supported,

    /// <summary>A number, date or amount differs from the sources.</summary>
    WrongFigure,

    /// <summary>The sources don't say this.</summary>
    NotInSources,

    /// <summary>The statement names a source that doesn't hold it.</summary>
    WrongSource,
}

/// <param name="Statement">The statement's number, from 1.</param>
public sealed record Verdict(int Statement, string Text, VerdictKind Kind);

/// <summary>The verifier's view of the final answer.</summary>
/// <param name="Checked">False if the verifier couldn't run, so nothing was checked.</param>
/// <param name="Flagged">True if the answer still has an unsupported statement after the retry.</param>
/// <param name="Attempts">How many answers were written: 1, or 2 after a retry.</param>
public sealed record VerifierVerdict(bool Checked, bool Flagged, int Attempts, IReadOnlyList<Verdict> Verdicts);

/// <summary>Model calls and tokens used by one agent during a run.</summary>
public sealed record AgentUsage(string Agent, int Calls, long InputTokens, long OutputTokens)
{
    [JsonIgnore]
    public long TotalTokens => InputTokens + OutputTokens;
}

/// <summary>
/// Everything a run has done so far. It passes from step to step and is saved in every checkpoint, so a run can
/// resume where it stopped. It holds evidence, including rows, so checkpoints expire and are deleted when the run ends.
/// </summary>
public sealed record RunState(
    string RunId,
    string SessionId,
    string Question,
    IReadOnlyList<Message> History,
    bool IsDataAvailable,
    IReadOnlyList<PlanStep>? Plan,
    IReadOnlyList<StepResult> Steps,
    IReadOnlyList<Citation> Sources,
    string? Answer,
    int Attempts,
    IReadOnlyList<Verdict>? Rejected,
    VerifierVerdict? Verdict,
    IReadOnlyList<AgentUsage> Usage,
    string? StoppedBy,
    DateTimeOffset Deadline,
    bool IsEmptyReply = false,
    bool IsDataPermitted = true)
{
    /// <param name="deadline">No new step or retry starts after this. It is kept in the checkpoints, so a resumed run doesn't get more time.</param>
    public static RunState Start(
        string runId, string sessionId, string question, IReadOnlyList<Message> history, bool isDataAvailable, DateTimeOffset deadline) =>
        new(runId, sessionId, question, history, isDataAvailable, null, [], [], null, 0, null, null, [], null, deadline);

    [JsonIgnore]
    public long TotalTokens => Usage.Sum(usage => usage.TotalTokens);

    /// <summary>The next step of the plan, or null when every step has run.</summary>
    [JsonIgnore]
    public PlanStep? NextStep => Plan is { } plan && Steps.Count < plan.Count ? plan[Steps.Count] : null;
}
