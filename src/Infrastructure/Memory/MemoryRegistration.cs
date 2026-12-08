using AgenticAi.Application.Memory;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Memory;

public static class MemoryRegistration
{
    /// <summary>
    /// Registers conversation memory, run checkpoints, run leases, the daily token counts and the request counts for the rate limit. With Cosmos DB, the host must register a
    /// <see cref="CosmosClient"/>, such as with Aspire's AddAzureCosmosClient.
    /// </summary>
    public static IServiceCollection AddMemory(this IServiceCollection services)
    {
        services.AddOptions<MemoryOptions>().BindConfiguration(MemoryOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<InMemoryConversationMemory>();
        services.AddSingleton<InMemoryRunStore>();
        services.AddSingleton<IConversationMemory>(provider => IsCosmos(provider)
            ? ActivatorUtilities.CreateInstance<CosmosConversationMemory>(provider)
            : provider.GetRequiredService<InMemoryConversationMemory>());
        services.AddSingleton<IRunStore>(provider => IsCosmos(provider)
            ? ActivatorUtilities.CreateInstance<CosmosRunStore>(provider)
            : provider.GetRequiredService<InMemoryRunStore>());
        services.AddSingleton<IUsageLedger>(provider => IsCosmos(provider)
            ? ActivatorUtilities.CreateInstance<CosmosUsageLedger>(provider)
            : ActivatorUtilities.CreateInstance<InMemoryUsageLedger>(provider));
        services.AddSingleton<IRequestCounter>(provider => IsCosmos(provider)
            ? ActivatorUtilities.CreateInstance<CosmosRequestCounter>(provider)
            : ActivatorUtilities.CreateInstance<InMemoryRequestCounter>(provider));
        services.AddSingleton<IRunLeases>(provider => IsCosmos(provider)
            ? ActivatorUtilities.CreateInstance<CosmosRunLeases>(provider)
            : ActivatorUtilities.CreateInstance<InMemoryRunLeases>(provider));
        return services;
    }

    private static bool IsCosmos(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<MemoryOptions>>().Value.Store is MemoryStore.Cosmos;
}
