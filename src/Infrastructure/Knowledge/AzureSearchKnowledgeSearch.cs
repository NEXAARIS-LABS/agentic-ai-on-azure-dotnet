using AgenticAi.Application.Knowledge;
using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Knowledge;

/// <summary>Azure AI Search merges its meaning and keyword results itself. Not yet run against Azure.</summary>
internal sealed class AzureSearchKnowledgeSearch(
    SearchClient client, Embedder embedder, IOptions<KnowledgeStoreOptions> options) : IKnowledgeSearch
{
    private const int Candidates = 50;

    public async Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken)
    {
        var embedding = await embedder.EmbedQuestionAsync(question, cancellationToken);
        var results = await client.SearchAsync<ChunkRecord>(question, CreateOptions(embedding, options.Value), cancellationToken);
        return await results.Value.GetResultsAsync()
            .Select(result => result.Document.ToFoundChunk())
            .ToListAsync(cancellationToken);
    }

    internal static SearchOptions CreateOptions(ReadOnlyMemory<float> embedding, KnowledgeStoreOptions options)
    {
        var search = new SearchOptions
        {
            Size = options.Top,
            Select =
            {
                nameof(ChunkRecord.Id), nameof(ChunkRecord.Source), nameof(ChunkRecord.Section),
                nameof(ChunkRecord.Page), nameof(ChunkRecord.Text),
            },
            VectorSearch = new()
            {
                Queries =
                {
                    new VectorizedQuery(embedding)
                    {
                        KNearestNeighborsCount = Candidates,
                        Fields = { nameof(ChunkRecord.Embedding) },
                    },
                },
            },
        };

        if (options.SemanticRanker)
        {
            search.QueryType = SearchQueryType.Semantic;
            search.SemanticSearch = new() { SemanticConfigurationName = AzureSearchKnowledgeIndex.RankerConfiguration };
        }

        return search;
    }
}
