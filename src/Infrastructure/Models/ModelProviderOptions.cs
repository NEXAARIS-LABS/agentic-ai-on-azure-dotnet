using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Infrastructure.Models;

public enum ModelProvider
{
    Ollama,
    Foundry,
}

public sealed class ModelProviderOptions
{
    public const string Section = "ModelProvider";

    [EnumDataType(typeof(ModelProvider))]
    public ModelProvider Provider { get; set; }

    /// <summary>For Foundry, the address that ends in /openai/v1/.</summary>
    [Required]
    public Uri? Endpoint { get; set; }

    /// <summary>How many tokens an Ollama model can read and write. Ollama silently cuts off anything longer.</summary>
    [Range(1_024, 1_000_000)]
    public int ContextLength { get; set; } = 8_192;

    /// <summary>How long to wait for the next piece of a reply. The first one waits for the model to load, which can take minutes.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan ResponseTimeout { get; set; } = TimeSpan.FromMinutes(5);
}
