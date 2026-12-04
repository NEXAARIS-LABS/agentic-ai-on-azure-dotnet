using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Infrastructure.Prompts;

internal sealed class FrontMatter
{
    [Required]
    public string Id { get; set; } = "";

    [Required]
    public string Version { get; set; } = "";

    [Required]
    public string Purpose { get; set; } = "";

    [Required]
    public string Owner { get; set; } = "";

    [Range(0.0, 2.0)]
    public float? Temperature { get; set; }

    [Range(0.0, 1.0)]
    public float? TopP { get; set; }

    [Range(1, 100_000)]
    public int MaxOutputTokens { get; set; }
}
