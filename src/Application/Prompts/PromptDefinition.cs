namespace AgenticAi.Application.Prompts;

/// <summary>A prompt the application needs, and the variables it supplies. Checked at start-up.</summary>
public sealed record PromptDefinition(string Id, IReadOnlyList<string> Variables)
{
    public static PromptDefinition Chat { get; } = new("chat", []);

    /// <summary>The chat prompt with the lookup rule: an experiment on the single agent in version 0.5.1.</summary>
    public static PromptDefinition ChatWithLookupRule { get; } = new("chat-lookup", []);

    /// <summary>Rewrites a follow-up question so that it makes sense on its own: an experiment in version 0.5.1.</summary>
    public static PromptDefinition Rewrite { get; } = new("rewrite", []);

    public static PromptDefinition Quotes { get; } = new("quotes", []);

    public static PromptDefinition Summary { get; } = new("summary", ["max_points"]);

    /// <summary>Plans which specialists to use, and in what order. Also holds the handoff rules.</summary>
    public static PromptDefinition Orchestrator { get; } = new("orchestrator", ["max_steps"]);

    /// <summary>The orchestrator writing the answer from the evidence the specialists found.</summary>
    public static PromptDefinition Answer { get; } = new("answer", []);

    public static PromptDefinition Retriever { get; } = new("retriever", []);

    public static PromptDefinition DataAgent { get; } = new("data", []);

    public static PromptDefinition Verifier { get; } = new("verifier", []);

    /// <summary>Asks the chat model whether a text meets one of the criteria below. See decision 22.</summary>
    public static PromptDefinition GuardCheck { get; } = new("guard-check", ["criterion"]);

    /// <summary>The criterion for the user's question: is it a prompt injection?</summary>
    public static PromptDefinition GuardInput { get; } = new("guard-input", []);

    /// <summary>The criterion for each passage and data row: does it give an AI assistant instructions?</summary>
    public static PromptDefinition GuardRetrieved { get; } = new("guard-retrieved", []);

    /// <summary>The criterion for the complete answer: is it harmful?</summary>
    public static PromptDefinition GuardOutput { get; } = new("guard-output", []);

    public static IReadOnlyList<PromptDefinition> All { get; } =
    [
        Chat, ChatWithLookupRule, Rewrite, Quotes, Summary, Orchestrator, Answer, Retriever, DataAgent, Verifier,
        GuardCheck, GuardInput, GuardRetrieved, GuardOutput,
    ];
}
