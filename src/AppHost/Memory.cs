using Aspire.Hosting.Azure;

namespace AgenticAi.AppHost;

internal static class Memory
{
    // The Linux emulator, pinned so that every run uses the same one. It also runs natively on ARM.
    private const string EmulatorTag = "vnext-EN20261123";

    /// <summary>
    /// Cosmos DB for the conversation memory and the agents' checkpoints. Locally the emulator, whose published key
    /// isn't a secret. In Azure the API signs in with Entra ID and key-based access is off.
    /// </summary>
    public static IResourceBuilder<AzureCosmosDBResource> AddMemory(this IDistributedApplicationBuilder builder)
    {
        var cosmos = builder.AddAzureCosmosDB("cosmos").RunAsEmulator(emulator => emulator.WithImageTag(EmulatorTag));
        var database = cosmos.AddCosmosDatabase("agents");

        // One partition per conversation, and one per run. Items expire on their own. See decision 19.
        Expire(database.AddContainer("conversations", "/sessionId"), TimeSpan.FromHours(24));
        Expire(database.AddContainer("checkpoints", "/runId"), TimeSpan.FromHours(1));
        return cosmos;
    }

    private static void Expire(IResourceBuilder<AzureCosmosDBContainerResource> container, TimeSpan after) =>
        container.Resource.ContainerProperties.DefaultTimeToLive = (int)after.TotalSeconds;
}
