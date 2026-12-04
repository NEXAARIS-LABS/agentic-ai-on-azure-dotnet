namespace AgenticAi.Application.Prompts;

/// <summary>A prompt the application needs, and the variables it supplies. Checked at start-up.</summary>
public sealed record PromptDefinition(string Id, IReadOnlyList<string> Variables)
{
    public static PromptDefinition Chat { get; } = new("chat", ["today"]);

    public static PromptDefinition Summary { get; } = new("summary", ["max_points"]);

    public static IReadOnlyList<PromptDefinition> All { get; } = [Chat, Summary];
}
