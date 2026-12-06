using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Application.Agents;

public enum ChatMode
{
    /// <summary>One agent with every tool, as in stage 3. The baseline.</summary>
    SingleAgent,

    /// <summary>An orchestrator that plans, a retriever and a data agent that look things up, and a verifier.</summary>
    MultiAgent,

    /// <summary>The single agent, followed by the verifier as a check step, with the same retry rule as the multi-agent path.</summary>
    SingleAgentVerified,
}

/// <summary>Which path answers questions.</summary>
public sealed class ChatModeOptions
{
    public const string Section = "Chat";

    public ChatMode Mode { get; set; } = ChatMode.SingleAgent;

    /// <summary>
    /// Gives the single agent the lookup rule: earlier answers are not evidence. Off unless set. The AppHost turns it on
    /// for every model profile: see decision 20.
    /// </summary>
    public bool LookupRule { get; set; }

    /// <summary>
    /// Rewrites a follow-up question so that it makes sense on its own before the single agent answers it. Variants B
    /// and C of the version 0.5.1 experiment. It added nothing, so it is off unless set.
    /// </summary>
    public bool RewriteFollowUps { get; set; }
}

/// <summary>Hard limits for the multi-agent path. When one is reached, the agents answer from what they have found.</summary>
public sealed class AgentOptions
{
    public const string Section = "Agents";

    /// <summary>The most specialist steps in a plan.</summary>
    [Range(1, 5)]
    public int MaxSteps { get; set; } = 3;

    /// <summary>The most rounds of tool calls in one specialist step.</summary>
    [Range(1, 5)]
    public int MaxToolRounds { get; set; } = 2;

    /// <summary>Input and output tokens for the whole question. No new step or retry starts once it is spent.</summary>
    [Range(1_000, 1_000_000)]
    public int MaxTokensPerQuestion { get; set; } = 40_000;

    /// <summary>No new step or retry starts after this. The answer is still written.</summary>
    [Range(typeof(TimeSpan), "00:00:05", "01:00:00")]
    public TimeSpan QuestionTimeout { get; set; } = TimeSpan.FromMinutes(4);

    /// <summary>A specialist step that takes longer than this is stopped, and the others go on.</summary>
    [Range(typeof(TimeSpan), "00:00:05", "01:00:00")]
    public TimeSpan StepTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
