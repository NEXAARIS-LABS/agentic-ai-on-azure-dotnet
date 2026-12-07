using Microsoft.Extensions.Configuration;

namespace AgenticAi.AppHost;

internal enum OllamaMode
{
    /// <summary>A container that uses the processor. Works on any computer.</summary>
    Cpu,

    /// <summary>A container that uses an NVIDIA graphics card.</summary>
    Gpu,

    /// <summary>An Ollama that is already running, at the endpoint below. Its models are not downloaded.</summary>
    Existing,
}

/// <summary>A pair of local models, and how the app answers by default with them: the path, and whether the single agent
/// has the lookup rule. See decision 20.</summary>
/// <param name="LookupRule">Off for a profile that doesn't set it, so that a profile written before version 0.5.1 still binds.</param>
/// <param name="ContentSafety">Off, Local or Azure: the guard by default with this profile. See decision 22.</param>
/// <param name="GuardChecks">
/// With the local guard, the targets that the chat model also checks against the written criteria, after the
/// classifier: UserInput, RetrievedText and ModelOutput. Empty for the classifier alone.
/// </param>
/// <param name="ClassifierChecks">With the local guard, the targets the classifier checks. Unset for questions and retrieved text.</param>
/// <param name="ClassifierRetrievedThreshold">The classifier's threshold for retrieved text. Unset for its usual one.</param>
internal sealed record ModelProfile(
    string Chat,
    string Embedding,
    string ChatMode,
    bool LookupRule = false,
    string ContentSafety = "Off",
    string[]? GuardChecks = null,
    string[]? ClassifierChecks = null,
    double? ClassifierRetrievedThreshold = null);

/// <summary>Where the local models run, and which ones they are.</summary>
/// <param name="ImageTag">The Ollama container's tag. Unset for the hosting package's default.</param>
/// <param name="ImageDigest">
/// The Ollama container's digest, as sha256:..., so that the image can't change under the tag. It replaces the tag. The
/// evaluation gate sets it, so that its baseline can't drift. See decision 23.
/// </param>
internal sealed record OllamaSettings(
    OllamaMode Mode, string Endpoint, string Profile, ModelProfile Models, string? ImageTag = null, string? ImageDigest = null)
{
    public static OllamaSettings Read(IConfiguration configuration)
    {
        var ollama = configuration.GetSection("Ollama");
        var profile = ollama["Profile"] ?? "";
        return new OllamaSettings(
            ollama.GetValue<OllamaMode>("Mode"),
            ollama["Endpoint"] ?? "",
            profile,
            ReadProfile(configuration, profile),
            ollama["ImageTag"] is { Length: > 0 } tag ? tag : null,
            ollama["ImageDigest"] is { Length: > 0 } digest ? digest : null);
    }

    public static ModelProfile ReadProfile(IConfiguration configuration, string name) =>
        configuration.GetSection($"ModelProfiles:{name}").Get<ModelProfile>()
            ?? throw new InvalidOperationException($"There is no model profile called '{name}'.");
}
