using AgenticAi.Infrastructure.Knowledge;
using Azure.Search.Documents.Models;

namespace AgenticAi.UnitTests;

/// <summary>The request only. Azure AI Search itself has not been used yet.</summary>
public class AzureSearchKnowledgeSearchTests
{
    [Fact]
    public void Searches_by_meaning_without_the_semantic_ranker_by_default()
    {
        var options = AzureSearchKnowledgeSearch.CreateOptions(new float[] { 1, 2 }, new KnowledgeStoreOptions { Top = 7 });

        Assert.Equal(7, options.Size);
        var query = Assert.IsType<VectorizedQuery>(Assert.Single(options.VectorSearch.Queries));
        Assert.Equal(["Embedding"], query.Fields);

        // The Free tier has no semantic ranker unless it is turned on.
        Assert.Null(options.SemanticSearch);
        Assert.Null(options.QueryType);
    }

    [Fact]
    public void Uses_the_semantic_ranker_when_it_is_turned_on()
    {
        var options = AzureSearchKnowledgeSearch.CreateOptions(
            new float[] { 1, 2 }, new KnowledgeStoreOptions { SemanticRanker = true });

        Assert.Equal(SearchQueryType.Semantic, options.QueryType);
        Assert.NotNull(options.SemanticSearch.SemanticConfigurationName);
    }
}
