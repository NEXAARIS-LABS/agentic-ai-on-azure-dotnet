namespace AgenticAi.Application.Prompts;

public interface IPromptProvider
{
    /// <summary>Fills in a prompt's variables. Never pass user input as a value: it belongs in a user message.</summary>
    Prompt Render(PromptDefinition definition, IReadOnlyDictionary<string, string> values);
}
