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

/// <summary>A pair of local models, and the path that answers by default with them. See decision 20.</summary>
internal sealed record ModelProfile(string Chat, string Embedding, string ChatMode);

/// <summary>Where the local models run, and which ones they are.</summary>
internal sealed record OllamaSettings(OllamaMode Mode, string Endpoint, string Profile, ModelProfile Models)
{
    public static OllamaSettings Read(IConfiguration configuration)
    {
        var ollama = configuration.GetSection("Ollama");
        var profile = ollama["Profile"] ?? "";
        return new OllamaSettings(
            ollama.GetValue<OllamaMode>("Mode"),
            ollama["Endpoint"] ?? "",
            profile,
            configuration.GetSection($"ModelProfiles:{profile}").Get<ModelProfile>()
                ?? throw new InvalidOperationException($"There is no model profile called '{profile}'."));
    }
}
