using AgenticAi.Application;
using AgenticAi.Application.Knowledge;
using AgenticAi.Infrastructure.Documents;
using AgenticAi.Infrastructure.Models;
using Azure.AI.DocumentIntelligence;
using Azure.Identity;
using Azure.Search.Documents.Indexes;
using Azure.Storage.Blobs;
using CommunityToolkit.VectorData.AzureAISearch;
using CommunityToolkit.VectorData.PgVector;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;

namespace AgenticAi.Infrastructure.Knowledge;

public static class KnowledgeRegistration
{
    /// <summary>Registers what is needed to search the documents.</summary>
    public static IServiceCollection AddKnowledgeSearch(this IServiceCollection services) =>
        services.AddStore().AddSingleton<IKnowledgeSearch>(provider => IsAzure(provider)
            ? ActivatorUtilities.CreateInstance<AzureSearchKnowledgeSearch>(
                provider, provider.GetRequiredService<SearchIndexClient>().GetSearchClient(Store(provider).Index))
            : ActivatorUtilities.CreateInstance<PostgresKnowledgeSearch>(provider));

    /// <summary>Registers what is needed to index the documents.</summary>
    public static IServiceCollection AddIndexing(this IServiceCollection services)
    {
        services.AddStore().AddSingleton<IKnowledgeIndex>(provider => IsAzure(provider)
            ? ActivatorUtilities.CreateInstance<AzureSearchKnowledgeIndex>(provider)
            : ActivatorUtilities.CreateInstance<KnowledgeIndex>(provider));

        services.AddOptions<IndexingOptions>()
            .BindConfiguration(IndexingOptions.Section)
            .ValidateDataAnnotations()
            .Validate(
                options => options.OverlapLength <= options.ChunkLength / 2,
                "Indexing:OverlapLength can be at most half of Indexing:ChunkLength.")
            .ValidateOnStart();
        services.AddOptions<DocumentOptions>()
            .BindConfiguration(DocumentOptions.Section)
            .ValidateDataAnnotations()
            .Validate(
                options => options.Extractor is DocumentExtractor.Local || options.Endpoint is { IsAbsoluteUri: true },
                "Documents:Endpoint must be a full address when Azure Document Intelligence is used.")
            .ValidateOnStart();

        return services
            .AddSingleton<IDocumentSource>(provider => new BlobDocumentSource(CreateBlobClient(provider)
                .GetBlobContainerClient(provider.GetRequiredService<IOptions<DocumentOptions>>().Value.Container)))
            .AddSingleton<IDocumentExtractor>(provider =>
                provider.GetRequiredService<IOptions<DocumentOptions>>().Value is
                { Extractor: DocumentExtractor.DocumentIntelligence, Endpoint: { } endpoint }
                    ? new AzureDocumentExtractor(new DocumentIntelligenceClient(endpoint, new DefaultAzureCredential()))
                    : new LocalDocumentExtractor())
            .AddSingleton<IChunkingStrategy, StructuredChunking>()
            .AddSingleton<IndexingUseCase>();
    }

    private static IServiceCollection AddStore(this IServiceCollection services)
    {
        services.AddOptions<KnowledgeStoreOptions>()
            .BindConfiguration(KnowledgeStoreOptions.Section)
            .ValidateDataAnnotations()
            .Validate(
                options => options.Store is KnowledgeStore.Postgres || options.Endpoint is { IsAbsoluteUri: true },
                "KnowledgeStore:Endpoint must be a full address when Azure AI Search is used.")
            .ValidateOnStart();

        return services
            .AddEmbeddings()
            .AddSingleton(provider => new SearchIndexClient(Store(provider).Endpoint, new DefaultAzureCredential()))
            .AddSingleton<VectorStoreCollection<Guid, ChunkRecord>>(provider => IsAzure(provider)
                ? new AzureAISearchCollection<Guid, ChunkRecord>(
                    provider.GetRequiredService<SearchIndexClient>(), Store(provider).Index)
                : new PostgresCollection<Guid, ChunkRecord>(ConnectionString(provider, "knowledge"), Store(provider).Index));
    }

    // A connection string that is a plain address means Azure, where the app signs in with Entra ID.
    private static BlobServiceClient CreateBlobClient(IServiceProvider provider)
    {
        var connection = ConnectionString(provider, "blobs");
        return connection.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? new BlobServiceClient(new Uri(connection), new DefaultAzureCredential())
            : new BlobServiceClient(connection);
    }

    private static string ConnectionString(IServiceProvider provider, string name) =>
        provider.GetRequiredService<IConfiguration>().GetConnectionString(name)
        ?? throw new InvalidOperationException($"The connection string '{name}' is missing.");

    private static KnowledgeStoreOptions Store(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<KnowledgeStoreOptions>>().Value;

    private static bool IsAzure(IServiceProvider provider) => Store(provider).Store is KnowledgeStore.AzureAISearch;
}
