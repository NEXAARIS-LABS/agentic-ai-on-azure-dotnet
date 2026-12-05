using System.Text.Json;
using AgenticAi.Application.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AgenticAi.Infrastructure.BusinessData;

/// <summary>Gets the data tools from the MCP server, found by service discovery as "mcp".</summary>
internal sealed partial class McpDataTools(
    IHttpClientFactory httpClients, ILoggerFactory loggerFactory, ILogger<McpDataTools> logger, TimeProvider time)
    : IDataTools, IAsyncDisposable
{
    public const string HttpClientName = "mcp";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    // A proxy in front of a stopped server can hold the connection until the timeout, so after a failure the chat
    // goes without the data tools for a while rather than make every question wait.
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private McpClient? _client;
    private DateTimeOffset _unavailableUntil = DateTimeOffset.MinValue;

    /// <summary>
    /// Connects if needed and lists the tools. One caller at a time, so that a failure can't close a connection that
    /// another question has just opened, and a question that waited sees the window set by the one before.
    /// </summary>
    public async Task<IReadOnlyList<AIFunction>?> GetToolsAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (time.GetUtcNow() < _unavailableUntil)
            {
                return null;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            try
            {
                _client ??= await ConnectAsync(timeout.Token);
                var tools = await _client.ListToolsAsync(cancellationToken: timeout.Token);
                return [.. tools.Select(tool => new DataTool(tool))];
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Documents still work without the data tools, so this isn't an error for the person asking.
                LogUnavailable(exception);
                _unavailableUntil = time.GetUtcNow() + RetryAfter;
                await DisconnectAsync();
                return null;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await DisconnectAsync();
        }
        finally
        {
            _lock.Release();
        }

        _lock.Dispose();
    }

    private async Task<McpClient> ConnectAsync(CancellationToken cancellationToken) =>
        await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri("http://mcp/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                httpClients.CreateClient(HttpClientName),
                loggerFactory,
                ownsHttpClient: true),
            loggerFactory: loggerFactory,
            cancellationToken: cancellationToken);

    // Called with the lock held.
    private async Task DisconnectAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
            _client = null;
        }
    }

    [LoggerMessage(LogLevel.Warning, "The data tools are unavailable.")]
    private partial void LogUnavailable(Exception exception);

    /// <summary>Calls an MCP tool and returns its structured result.</summary>
    private sealed class DataTool(McpClientTool tool) : DelegatingAIFunction(tool)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var result = await tool.CallAsync(arguments, cancellationToken: cancellationToken);
            if (result.IsError is true)
            {
                throw new DataToolException(string.Join(' ', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
            }

            return result.StructuredContent?.Deserialize<DataToolResult>(JsonSerializerOptions.Web)
                ?? throw new InvalidDataException($"The tool {Name} returned no rows.");
        }
    }
}
