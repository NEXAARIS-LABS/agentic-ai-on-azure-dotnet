using System.Text.Json;
using AgenticAi.AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Testing;
using Microsoft.Azure.Cosmos;

namespace AgenticAi.DataTests;

/// <summary>
/// Starts the Cosmos DB emulator from the AppHost, with the database and containers the app uses, and nothing else.
/// Needs Docker. The tests are skipped without it, except in CI.
/// </summary>
[CollectionDefinition]
public sealed class CosmosStore : ICollectionFixture<CosmosApp>;

/// <inheritdoc cref="CosmosStore" />
public sealed class CosmosApp : IAsyncLifetime
{
    private static readonly HashSet<string> MemoryResources = ["cosmos", "agents", "conversations", "checkpoints", "usage", "limits"];

    private DistributedApplication? _app;
    private CosmosClient? _client;

    public string? SkipReason { get; private set; }

    public CosmosClient Client
    {
        get
        {
            Assert.SkipWhen(SkipReason is not null, SkipReason ?? "");
            return _client!;
        }
    }

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("CI") is null && !await DataApp.IsDockerAvailableAsync())
        {
            SkipReason = "Docker isn't running. The Cosmos DB tests start the emulator in a container.";
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), timeout.Token);
        foreach (var resource in builder.Resources.Where(IsRestOfApp).ToList())
        {
            builder.Resources.Remove(resource);
        }

        _app = await builder.BuildAsync(timeout.Token);
        await _app.StartAsync(timeout.Token);
        await _app.ResourceNotifications.WaitForResourceHealthyAsync("cosmos", timeout.Token);

        // As the API's client does for the emulator: gateway mode, and only the emulator's own address.
        _client = new CosmosClient(
            await _app.GetConnectionStringAsync("cosmos", timeout.Token),
            new CosmosClientOptions
            {
                ConnectionMode = ConnectionMode.Gateway,
                LimitToEndpoint = true,
                UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web),
            });

        // The emulator creates the containers just after it reports healthy.
        foreach (var container in new[] { "conversations", "checkpoints", "usage", "limits" })
        {
            while (true)
            {
                try
                {
                    await _client.GetContainer("agents", container).ReadContainerAsync(cancellationToken: timeout.Token);
                    break;
                }
                catch (CosmosException exception) when (exception.StatusCode is System.Net.HttpStatusCode.NotFound)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), timeout.Token);
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    private static bool IsRestOfApp(IResource resource) =>
        !MemoryResources.Contains(resource.Name)
        && resource is not ParameterResource
        && (resource is DotnetProjectResource || resource.GetType().Assembly != typeof(DotnetProjectResource).Assembly);
}
