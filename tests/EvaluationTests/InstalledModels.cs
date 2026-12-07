using System.Net.Http.Json;
using System.Text.Json;
using AgenticAi.AppHost;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// Which Ollama and which exact models a run used. Ollama pulls a model by its tag, and a tag can be moved to new weights,
/// so the digest of each model is recorded. The evaluation gate pins them, and a run stops before its first question if
/// a model isn't the pinned one. See decision 23.
/// </summary>
internal static class InstalledModels
{
    public const string OllamaVersion = "Ollama version";
    public const string OllamaImage = "Ollama image";
    public const string ModelDigests = "Model digests";

    /// <summary>The run's Ollama and models, as settings to save with its results.</summary>
    public static async Task<Dictionary<string, string>> DescribeAsync(HttpClient ollama, OllamaSettings settings, CancellationToken cancellationToken)
    {
        var version = await ollama.GetFromJsonAsync<JsonElement>("/api/version", cancellationToken);
        var tags = await ollama.GetFromJsonAsync<JsonElement>("/api/tags", cancellationToken);
        var installed = tags.GetProperty("models").EnumerateArray()
            .Select(model => (Name: model.GetProperty("name").GetString()!, Digest: model.GetProperty("digest").GetString()!))
            .Where(model => Uses(settings, model.Name))
            .ToDictionary(model => model.Name, model => WithAlgorithm(model.Digest), StringComparer.Ordinal);

        var described = new Dictionary<string, string>
        {
            [OllamaVersion] = version.GetProperty("version").GetString()!,
            [ModelDigests] = Format(installed),
        };
        if (settings.ImageDigest is { } digest)
        {
            described[OllamaImage] = $"ollama/ollama@{WithAlgorithm(digest)}";
        }
        else if (settings.ImageTag is { } tag)
        {
            described[OllamaImage] = $"ollama/ollama:{tag}";
        }

        return described;
    }

    /// <summary>What differs between the pinned models and those installed: empty when every pinned model is installed as pinned.</summary>
    public static List<string> Differences(IReadOnlyDictionary<string, string> pinned, IReadOnlyDictionary<string, string> installed) =>
        pinned.OrderBy(pin => pin.Key, StringComparer.Ordinal).Select(pin => installed.TryGetValue(pin.Key, out var digest)
                ? digest == WithAlgorithm(pin.Value) ? null : $"{pin.Key} is {digest}, but {WithAlgorithm(pin.Value)} is pinned"
                : $"{pin.Key} isn't installed")
            .OfType<string>()
            .ToList();

    /// <summary>Reads "name=sha256:digest" pairs, separated by commas or semicolons, as the gate's workflow sets them.</summary>
    public static Dictionary<string, string> Parse(string text) =>
        text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => pair.Split('=', 2, StringSplitOptions.TrimEntries))
            .ToDictionary(
                pair => pair[0],
                pair => pair.Length == 2 && pair[1].Length > 0 ? WithAlgorithm(pair[1]) : throw new FormatException($"'{pair[0]}' has no digest."),
                StringComparer.Ordinal);

    public static string Format(IReadOnlyDictionary<string, string> digests) =>
        string.Join("; ", digests.OrderBy(model => model.Key, StringComparer.Ordinal).Select(model => $"{model.Key}={model.Value}"));

    private static string WithAlgorithm(string digest) => digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest : $"sha256:{digest}";

    // Ollama names a model pulled without a tag with ":latest".
    private static bool Uses(OllamaSettings settings, string installed) =>
        new[] { settings.Models.Chat, settings.Models.Embedding }.Any(model => installed == model || installed == $"{model}:latest");
}
