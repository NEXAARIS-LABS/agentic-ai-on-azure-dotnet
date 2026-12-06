namespace AgenticAi.Application.Prompts;

/// <summary>A prompt the application needs, and the variables it supplies. Checked at start-up.</summary>
public sealed record PromptDefinition(string Id, IReadOnlyList<string> Variables)
{
    public static PromptDefinition Chat { get; } = new("chat", []);

    public static PromptDefinition Quotes { get; } = new("quotes", []);

    public static PromptDefinition Summary { get; } = new("summary", ["max_points"]);

    /// <summary>Plans which specialists to use, and in what order. Also holds the handoff rules.</summary>
    public static PromptDefinition Orchestrator { get; } = new("orchestrator", ["max_steps"]);

    /// <summary>The orchestrator writing the answer from the evidence the specialists found.</summary>
    public static PromptDefinition Answer { get; } = new("answer", []);

    public static PromptDefinition Retriever { get; } = new("retriever", []);

    public static PromptDefinition DataAgent { get; } = new("data", []);

    public static PromptDefinition Verifier { get; } = new("verifier", []);

    public static IReadOnlyList<PromptDefinition> All { get; } =
        [Chat, Quotes, Summary, Orchestrator, Answer, Retriever, DataAgent, Verifier];
}
