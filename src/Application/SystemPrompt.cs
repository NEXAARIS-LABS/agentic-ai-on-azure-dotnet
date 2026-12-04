namespace AgenticAi.Application;

/// <summary>Prompts are files in the Prompts folder. To change one, add a new version and point to it here.</summary>
internal static class SystemPrompt
{
    public static string Chat { get; } = Read("chat.v1.md");

    private static string Read(string name)
    {
        using var stream = typeof(SystemPrompt).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
