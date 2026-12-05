namespace AgenticAi.Application.Prompts;

/// <summary>What the model reads about a tool, from a versioned file in prompts/tools.</summary>
public sealed record ToolDescription(
    string Name, string Version, string Description, IReadOnlyDictionary<string, string> Parameters);

public interface IToolDescriptions
{
    /// <summary>Throws if there is no file for the tool.</summary>
    ToolDescription Find(string name);
}
