using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Application.Knowledge;

public sealed class IndexingOptions
{
    public const string Section = "Indexing";

    /// <summary>The most characters in a chunk. A table is never split, so it can be longer.</summary>
    [Range(200, 10_000)]
    public int ChunkLength { get; set; } = 1_200;

    /// <summary>How many characters to repeat when a section is split. At most half of the chunk length.</summary>
    [Range(0, 5_000)]
    public int OverlapLength { get; set; } = 100;
}

public sealed class EmbeddingOptions
{
    public const string Section = "Embedding";

    /// <summary>The model name in Ollama, or the deployment name in Microsoft Foundry.</summary>
    [Required]
    public string Model { get; set; } = "";

    /// <summary>Some models expect a prefix that says what the text is for.</summary>
    public string DocumentPrefix { get; set; } = "";

    public string QueryPrefix { get; set; } = "";

    [Range(1, 1_000)]
    public int BatchSize { get; set; } = 32;
}
