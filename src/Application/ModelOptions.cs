using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application;

/// <summary>Settings for the model. Temperature, top_p and the reply length belong to each prompt.</summary>
public sealed class ModelOptions
{
    public const string Section = "Model";

    /// <summary>The model name in Ollama, or the deployment name in Microsoft Foundry.</summary>
    [Required]
    public string Name { get; set; } = "";

    /// <summary>Set to false for models that reject temperature and top_p, such as some reasoning models.</summary>
    public bool AcceptsSampling { get; set; } = true;

    /// <summary>
    /// How much a reasoning model in Microsoft Foundry reasons before it answers, such as Low. Unset leaves the model's
    /// own default. Ollama models are always asked not to reason (decision 12).
    /// </summary>
    public ReasoningEffort? ReasoningEffort { get; set; }

    /// <summary>Roughly how much of a conversation to send. Older messages are left out.</summary>
    [Range(1, 1_000_000)]
    public int MaxHistoryTokens { get; set; } = 2_500;

    /// <summary>Roughly how much text from the documents to send. The lowest-ranked chunks are left out.</summary>
    [Range(1, 1_000_000)]
    public int MaxContextTokens { get; set; } = 2_000;

    /// <summary>How many rounds of tool calls the model can make. After the last one, it has to answer.</summary>
    [Range(1, 10)]
    public int MaxToolRounds { get; set; } = 4;
}
