using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Infrastructure.Knowledge;

public enum KnowledgeStore
{
    Postgres,
    AzureAISearch,
}

public sealed class KnowledgeStoreOptions
{
    public const string Section = "KnowledgeStore";

    [EnumDataType(typeof(KnowledgeStore))]
    public KnowledgeStore Store { get; set; }

    /// <summary>The address of Azure AI Search. Postgres uses the "knowledge" connection string instead.</summary>
    public Uri? Endpoint { get; set; }

    [Required]
    public string Index { get; set; } = "knowledge";

    /// <summary>How many chunks a search returns.</summary>
    [Range(1, 50)]
    public int Top { get; set; } = 5;

    /// <summary>Reorders results with the Azure AI Search semantic ranker, which has a monthly free limit.</summary>
    public bool SemanticRanker { get; set; }
}
