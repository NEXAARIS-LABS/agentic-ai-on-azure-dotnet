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
        // Plain HTTP on loopback, the same on every computer. With a developer certificate, Aspire switches the emulator
        // to HTTPS, and on a computer without a trusted one, such as a CI runner, the client and the emulator disagree.
        // The method is still marked experimental. It only changes the local emulator.
        // The emulator sends usage data to Microsoft unless ENABLE_TELEMETRY is false, and nothing here needs it to.
#pragma warning disable ASPIRECERTIFICATES001
        var cosmos = builder.AddAzureCosmosDB("cosmos")
            .RunAsEmulator(emulator => emulator
                .WithImageTag(EmulatorTag)
                .WithoutHttpsCertificate()
                .WithEnvironment("ENABLE_TELEMETRY", "false"));
#pragma warning restore ASPIRECERTIFICATES001
        var database = cosmos.AddCosmosDatabase("agents");

        // One partition per conversation, and one per run, which also holds its owner and its lease. Items expire on their
        // own. See decision 19.
        Expire(database.AddContainer("conversations", "/sessionId"), TimeSpan.FromHours(24));
        Expire(database.AddContainer("checkpoints", "/runId"), TimeSpan.FromHours(1));

        // One partition per user, for the daily token budget and the questions-a-minute limit.
        Expire(database.AddContainer("usage", "/userId"), TimeSpan.FromDays(2));
        Expire(database.AddContainer("limits", "/userId"), TimeSpan.FromMinutes(2));
        return cosmos;
    }

    private static void Expire(IResourceBuilder<AzureCosmosDBContainerResource> container, TimeSpan after) =>
        container.Resource.ContainerProperties.DefaultTimeToLive = (int)after.TotalSeconds;
}
