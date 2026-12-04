using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Application;

public sealed class ModelOptions
{
    public const string Section = "Model";

    /// <summary>The model name in Ollama, or the deployment name in Microsoft Foundry.</summary>
    [Required]
    public string Name { get; set; } = "";

    /// <summary>Leave empty for models that don't accept it, such as some reasoning models.</summary>
    [Range(0.0, 2.0)]
    public float? Temperature { get; set; }

    /// <summary>Leave empty for models that don't accept it, such as some reasoning models.</summary>
    [Range(0.0, 1.0)]
    public float? TopP { get; set; }

    [Range(1, 100_000)]
    public int MaxOutputTokens { get; set; } = 1_000;
}
