namespace AgenticAi.Application.Prompts;

/// <summary>A prompt the application needs, and the variables it supplies. Checked at start-up.</summary>
public sealed record PromptDefinition(string Id, IReadOnlyList<string> Variables)
{
    public static PromptDefinition Chat { get; } = new("chat", []);

    public static PromptDefinition Quotes { get; } = new("quotes", []);

    public static PromptDefinition Summary { get; } = new("summary", ["max_points"]);

    public static IReadOnlyList<PromptDefinition> All { get; } = [Chat, Quotes, Summary];
}
