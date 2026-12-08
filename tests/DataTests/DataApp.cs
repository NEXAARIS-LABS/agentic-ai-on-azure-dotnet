using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using AgenticAi.AppHost;
using AgenticAi.Identity;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

namespace AgenticAi.DataTests;

/// <summary>
/// Starts SQL Server, the migrator, Data API builder and the MCP server from the AppHost, as the app does. The rest of
/// the app is removed, so no model or documents are needed. Needs Docker. The tests are skipped without it, except in CI.
/// </summary>
[CollectionDefinition]
public sealed class DataChain : ICollectionFixture<DataApp>;

/// <inheritdoc cref="DataChain" />
public class DataApp : IAsyncLifetime
{
    private static readonly HashSet<string> DataResources = ["sql", "business", "migrator", "dab", "mcp"];

    private DistributedApplication? _app;

    public string? SkipReason { get; protected set; }

    /// <summary>Arguments for the AppHost, as on its command line.</summary>
    protected virtual string[] Arguments => [];

    public virtual async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("CI") is null && !await IsDockerAvailableAsync())
        {
            SkipReason = "Docker isn't running. The data tests start SQL Server and Data API builder in containers.";
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), Arguments, timeout.Token);
        foreach (var resource in builder.Resources.Where(IsRestOfApp).ToList())
        {
            builder.Resources.Remove(resource);
        }

        _app = await builder.BuildAsync(timeout.Token);
        var logs = new ConcurrentQueue<string>();
        _ = CollectLogsAsync(_app, logs, timeout.Token);
        try
        {
            await _app.StartAsync(timeout.Token);
            await _app.ResourceNotifications.WaitForResourceHealthyAsync("mcp", timeout.Token);
        }
        catch (OperationCanceledException exception)
        {
            throw new TimeoutException($"The data resources didn't start.\n{Describe(_app, logs)}", exception);
        }
        catch (DistributedApplicationException exception)
        {
            // Give the logs a moment to arrive, so that the reason is in the message.
            await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None);
            throw new InvalidOperationException(
                $"{exception.Message}\n{Describe(_app, logs)}\n{await ReadStoppedContainerLogsAsync()}", exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    public DistributedApplication App
    {
        get
        {
            Assert.SkipWhen(SkipReason is not null, SkipReason ?? "");
            return _app!;
        }
    }

    public Uri DataApiBuilder => App.GetEndpoint("dab", "http");

    /// <summary>Connects as the API does, with a token signed with the key the AppHost generated for this run.</summary>
    public virtual async Task<McpClient> ConnectAsync(CancellationToken cancellationToken)
    {
        var key = await Parameter("development-signing-key").GetValueAsync(cancellationToken);
        return await ConnectAsync(DevelopmentTokens.ForService(key!, "mcp", "api", Roles.ToolsCall, TimeProvider.System), cancellationToken);
    }

    /// <summary>Connects to the MCP server with the given token.</summary>
    public async Task<McpClient> ConnectAsync(string token, CancellationToken cancellationToken)
    {
        var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(App.GetEndpoint("mcp", "http"), "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                http,
                ownsHttpClient: true),
            cancellationToken: cancellationToken);
    }

    /// <summary>Signs in as the server administrator.</summary>
    public async Task<SqlConnection> OpenAsAdministratorAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(await App.GetConnectionStringAsync("business", cancellationToken));
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>Signs in as the login that Data API builder uses.</summary>
    public async Task<SqlConnection> OpenAsReaderAsync(CancellationToken cancellationToken)
    {
        var admin = await App.GetConnectionStringAsync("business", cancellationToken);
        var password = Parameter("reader-password");
        var reader = new SqlConnectionStringBuilder(admin)
        {
            UserID = "data_api_reader",
            Password = await password.GetValueAsync(cancellationToken),
        };
        var connection = new SqlConnection(reader.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private ParameterResource Parameter(string name) =>
        App.Services.GetRequiredService<DistributedApplicationModel>().Resources
            .OfType<ParameterResource>().Single(resource => resource.Name == name);

    // Parameters stay, and so does the resource that builds the projects before they start, which Aspire adds itself.
    private static bool IsRestOfApp(IResource resource) =>
        !DataResources.Contains(resource.Name)
        && resource is not ParameterResource
        && (resource is DotnetProjectResource || resource.GetType().Assembly != typeof(DotnetProjectResource).Assembly);

    // Copies every resource's log, so that a failure in CI can be read.
    private static async Task CollectLogsAsync(DistributedApplication app, ConcurrentQueue<string> logs, CancellationToken cancellationToken)
    {
        var resources = app.Services.GetRequiredService<ResourceLoggerService>();
        await Task.WhenAll(ResourceNames(app).Select(async name =>
        {
            try
            {
                await foreach (var batch in resources.WatchAsync(name).WithCancellation(cancellationToken))
                {
                    foreach (var line in batch)
                    {
                        logs.Enqueue($"{name}: {line.Content}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }));
    }

    private static string Describe(DistributedApplication app, ConcurrentQueue<string> logs)
    {
        var states = ResourceNames(app).Select(name => app.ResourceNotifications.TryGetCurrentState(name, out var state)
            ? $"{name}: {state.Snapshot.State?.Text} {state.Snapshot.HealthStatus}"
            : $"{name}: not started");
        return string.Join('\n', states.Concat(["Last log lines:"]).Concat(logs.TakeLast(80)));
    }

    // Every resource left in the model, including the ones that build the projects.
    private static IEnumerable<string> ResourceNames(DistributedApplication app) =>
        app.Services.GetRequiredService<DistributedApplicationModel>().Resources
            .Where(resource => resource is not ParameterResource)
            .Select(resource => resource.Name);

    // The logs of the containers that stopped, read before the app removes them.
    private static async Task<string> ReadStoppedContainerLogsAsync()
    {
        var names = await RunDockerAsync("ps -a --filter status=exited --format {{.Names}}");
        var logs = new List<string>();
        foreach (var name in names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            logs.Add($"docker logs {name}:\n{await RunDockerAsync($"logs --tail 60 {name}")}");

            // The telemetry settings, with the key replaced by its shape.
            var settings = await RunDockerAsync($"inspect {name} --format \"{{{{range .Config.Env}}}}{{{{println .}}}}{{{{end}}}}\"");
            logs.AddRange(settings.Split('\n').Where(line => line.StartsWith("OTEL_", StringComparison.Ordinal)).Select(line =>
                line.StartsWith("OTEL_EXPORTER_OTLP_HEADERS=", StringComparison.Ordinal)
                    ? $"OTEL_EXPORTER_OTLP_HEADERS has {line.Length - 27} characters: {string.Concat(line[27..].Select(c => char.IsLetterOrDigit(c) ? 'x' : c))}"
                    : line));
        }

        return string.Join('\n', logs);
    }

    internal static async Task<string> RunDockerAsync(string arguments)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = docker.StandardOutput.ReadToEndAsync();
        var error = docker.StandardError.ReadToEndAsync();
        await docker.WaitForExitAsync();
        return await output + await error;
    }

    internal static async Task<bool> IsDockerAvailableAsync()
    {
        try
        {
            using var docker = Process.Start(new ProcessStartInfo("docker", "info --format {{.ServerVersion}}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await docker.WaitForExitAsync(timeout.Token);
            return docker.ExitCode == 0;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return false;
        }
    }
}
