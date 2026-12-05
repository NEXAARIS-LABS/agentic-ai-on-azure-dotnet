using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using AgenticAi.Application.Prompts;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AgenticAi.Infrastructure.Prompts;

/// <summary>Holds the prompts from the prompts folder. The constructor fails if any of them can't be used.</summary>
internal sealed partial class PromptProvider : IPromptProvider
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .Build();

    private readonly Dictionary<string, (FrontMatter Settings, string Body)> _prompts = [];

    public PromptProvider(IReadOnlyDictionary<string, string> files, IEnumerable<PromptDefinition> required)
    {
        foreach (var (name, text) in files)
        {
            var prompt = Parse(name, text);
            if (!_prompts.TryAdd(prompt.Settings.Id, prompt))
            {
                throw new InvalidDataException($"{name}: another prompt already has the id '{prompt.Settings.Id}'.");
            }
        }

        foreach (var definition in required)
        {
            if (!_prompts.TryGetValue(definition.Id, out var prompt))
            {
                throw new InvalidDataException($"The prompt '{definition.Id}' is missing.");
            }

            var unresolved = Variable().Matches(prompt.Body)
                .Select(match => match.Groups[1].Value)
                .Except(definition.Variables)
                .ToList();
            if (unresolved.Count > 0)
            {
                throw new InvalidDataException(
                    $"The prompt '{definition.Id}' has unresolved variables: {string.Join(", ", unresolved)}.");
            }
        }
    }

    /// <summary>Loads the prompt files that are built into this assembly.</summary>
    public static PromptProvider Load()
    {
        var assembly = typeof(PromptProvider).Assembly;
        var files = assembly.GetManifestResourceNames()
            .Where(name => name.EndsWith(".md", StringComparison.Ordinal) && !name.StartsWith("tools/", StringComparison.Ordinal))
            .ToDictionary(name => name, name =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return reader.ReadToEnd();
            });

        return new PromptProvider(files, PromptDefinition.All);
    }

    public Prompt Render(PromptDefinition definition, IReadOnlyDictionary<string, string> values)
    {
        var (settings, body) = _prompts[definition.Id];
        var text = Variable().Replace(body, match => values[match.Groups[1].Value]);
        return new Prompt(
            settings.Id, settings.Version, text, settings.Temperature, settings.TopP, settings.MaxOutputTokens);
    }

    private static (FrontMatter Settings, string Body) Parse(string name, string text)
    {
        var match = File().Match(text.ReplaceLineEndings("\n"));
        if (!match.Success)
        {
            throw new InvalidDataException($"{name}: expected front matter between two --- lines, then the prompt.");
        }

        try
        {
            var settings = Yaml.Deserialize<FrontMatter>(match.Groups[1].Value);
            Validator.ValidateObject(settings, new ValidationContext(settings), validateAllProperties: true);
            return (settings, match.Groups[2].Value.Trim());
        }
        catch (Exception exception) when (exception is YamlException or ValidationException)
        {
            throw new InvalidDataException($"{name}: {exception.Message}", exception);
        }
    }

    [GeneratedRegex(@"\A---\n(.+?)\n---\n(.*\S.*)\z", RegexOptions.Singleline)]
    private static partial Regex File();

    [GeneratedRegex(@"\{\{\s*(.*?)\s*\}\}")]
    private static partial Regex Variable();
}
