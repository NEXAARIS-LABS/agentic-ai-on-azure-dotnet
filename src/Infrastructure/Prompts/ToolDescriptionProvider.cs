using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using AgenticAi.Application.Prompts;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AgenticAi.Infrastructure.Prompts;

/// <summary>Holds the tool descriptions from prompts/tools. The constructor fails if any of them can't be used.</summary>
public sealed partial class ToolDescriptionProvider : IToolDescriptions
{
    private const string Folder = "tools/";

    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .Build();

    private readonly Dictionary<string, ToolDescription> _tools = [];

    public ToolDescriptionProvider(IReadOnlyDictionary<string, string> files)
    {
        foreach (var (name, text) in files)
        {
            var tool = Parse(name, text);
            if (!_tools.TryAdd(tool.Name, tool))
            {
                throw new InvalidDataException($"{name}: another tool already has the id '{tool.Name}'.");
            }
        }
    }

    /// <summary>Loads the tool files that are built into this assembly.</summary>
    public static ToolDescriptionProvider Load()
    {
        var assembly = typeof(ToolDescriptionProvider).Assembly;
        return new ToolDescriptionProvider(assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Folder, StringComparison.Ordinal))
            .ToDictionary(name => name, name =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return reader.ReadToEnd();
            }));
    }

    public ToolDescription Find(string name) =>
        _tools.TryGetValue(name, out var tool) ? tool : throw new InvalidDataException($"The tool '{name}' has no description file.");

    private static ToolDescription Parse(string name, string text)
    {
        var match = File().Match(text.ReplaceLineEndings("\n"));
        if (!match.Success)
        {
            throw new InvalidDataException($"{name}: expected front matter between two --- lines, then the description.");
        }

        try
        {
            var settings = Yaml.Deserialize<ToolFrontMatter>(match.Groups[1].Value);
            Validator.ValidateObject(settings, new ValidationContext(settings), validateAllProperties: true);
            return new ToolDescription(settings.Id, settings.Version, match.Groups[2].Value.Trim(), settings.Parameters);
        }
        catch (Exception exception) when (exception is YamlException or ValidationException)
        {
            throw new InvalidDataException($"{name}: {exception.Message}", exception);
        }
    }

    [GeneratedRegex(@"\A---\n(.+?)\n---\n(.*\S.*)\z", RegexOptions.Singleline)]
    private static partial Regex File();

    private sealed class ToolFrontMatter
    {
        [Required, RegularExpression("^[a-z][a-z_]{2,63}$", ErrorMessage = "The id must be lower case words joined by underscores.")]
        public string Id { get; set; } = "";

        [Required]
        public string Version { get; set; } = "";

        [Required]
        public string Purpose { get; set; } = "";

        [Required]
        public string Owner { get; set; } = "";

        /// <summary>A description for each parameter. Every parameter needs one.</summary>
        public Dictionary<string, string> Parameters { get; set; } = [];
    }
}
