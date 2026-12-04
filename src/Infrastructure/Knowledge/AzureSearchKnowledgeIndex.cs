using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;

namespace AgenticAi.Infrastructure.Knowledge;

/// <summary>Also sets up the semantic ranker, which the connector doesn't support.</summary>
internal sealed class AzureSearchKnowledgeIndex(
    VectorStoreCollection<Guid, ChunkRecord> collection,
    SearchIndexClient client,
    IOptions<KnowledgeStoreOptions> options) : KnowledgeIndex(collection)
{
    public const string RankerConfiguration = "default";

    protected override async Task CreateAsync(CancellationToken cancellationToken)
    {
        await base.CreateAsync(cancellationToken);
        if (!options.Value.SemanticRanker)
        {
            return;
        }

        SearchIndex index = await client.GetIndexAsync(options.Value.Index, cancellationToken);
        index.SemanticSearch = new SemanticSearch
        {
            Configurations =
            {
                new SemanticConfiguration(RankerConfiguration, new SemanticPrioritizedFields
                {
                    TitleField = new SemanticField(nameof(ChunkRecord.Section)),
                    ContentFields = { new SemanticField(nameof(ChunkRecord.Text)) },
                }),
            },
        };
        await client.CreateOrUpdateIndexAsync(index, cancellationToken: cancellationToken);
    }
}
