using AgenticAi.Application.Knowledge;
using Microsoft.Extensions.VectorData;

namespace AgenticAi.Infrastructure.Knowledge;

/// <summary>How a chunk is stored, in both Postgres and Azure AI Search.</summary>
internal sealed class ChunkRecord
{
    /// <summary>Changing this means creating a new index.</summary>
    public const int Dimensions = 768;

    [VectorStoreKey]
    public Guid Id { get; set; }

    [VectorStoreData(IsIndexed = true)]
    public string Source { get; set; } = "";

    /// <summary>The position in the document. The first chunk also records whether the document is complete.</summary>
    [VectorStoreData(IsIndexed = true)]
    public int Number { get; set; }

    [VectorStoreData(IsFullTextIndexed = true)]
    public string? Section { get; set; }

    [VectorStoreData]
    public int? Page { get; set; }

    [VectorStoreData(IsFullTextIndexed = true)]
    public string Text { get; set; } = "";

    [VectorStoreData]
    public string ContentHash { get; set; } = "";

    [VectorStoreData]
    public string DocumentHash { get; set; } = "";

    [VectorStoreVector(Dimensions)]
    public ReadOnlyMemory<float> Embedding { get; set; }

    public FoundChunk ToFoundChunk() => new(Id.ToString(), Source, Section, Page, Text);
}
