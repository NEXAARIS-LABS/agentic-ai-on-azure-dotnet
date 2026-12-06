extern alias McpServerApp;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AgenticAi.Application.BusinessData;
using AgenticAi.Identity;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AgenticAi.DataTests;

/// <summary>Calls the MCP server with an MCP client, as the API does. The data comes from a fake, so no database is needed.</summary>
public class McpServerTests(McpServerFactory factory) : IClassFixture<McpServerFactory>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lists_the_read_only_tools_with_the_descriptions_from_their_files()
    {
        await using var client = await factory.ConnectAsync(Cancellation);

        var tools = await client.ListToolsAsync(cancellationToken: Cancellation);

        Assert.Equal(
            ["find_customer", "list_orders", "list_tickets", "ticket_summary"],
            tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        var descriptions = ToolDescriptionProvider.Load();
        Assert.All(tools, tool =>
        {
            var file = descriptions.Find(tool.Name);
            Assert.Equal(file.Description, tool.Description);
            Assert.Equal(
                file.Parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal),
                tool.JsonSchema.GetProperty("properties").EnumerateObject()
                    .Select(property => KeyValuePair.Create(property.Name, property.Value.GetProperty("description").GetString()!))
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal));

            var annotations = tool.ProtocolTool.Annotations!;
            Assert.True(annotations.ReadOnlyHint);
            Assert.False(annotations.DestructiveHint);
            Assert.False(annotations.OpenWorldHint);
        });
    }

    [Fact]
    public async Task Returns_the_rows_as_structured_content()
    {
        await using var client = await factory.ConnectAsync(Cancellation);

        var result = await client.CallToolAsync(
            "list_orders", new Dictionary<string, object?> { ["customer_name"] = "Maya Patel" }, cancellationToken: Cancellation);

        Assert.NotEqual(true, result.IsError);
        var content = result.StructuredContent!.Value;
        Assert.Equal(1, content.GetProperty("rowCount").GetInt32());
        Assert.False(content.GetProperty("hasMore").GetBoolean());
        var row = Assert.Single(content.GetProperty("rows").EnumerateArray());
        Assert.Equal("Heron", row.GetProperty("bike").GetString());
        Assert.Equal("2026-08-03", row.GetProperty("startsOn").GetString());
    }

    [Theory]
    [InlineData("list_tickets", "status", "pending", "status must be open, waiting or closed.")]
    [InlineData("list_orders", "customer_name", "' or 1 eq 1", "customer_name must be a name of 2 to 100 letters.")]
    public async Task Sends_invalid_input_back_to_the_model_as_a_tool_error(
        string tool, string parameter, string value, string message)
    {
        await using var client = await factory.ConnectAsync(Cancellation);

        var result = await client.CallToolAsync(
            tool, new Dictionary<string, object?> { [parameter] = value }, cancellationToken: Cancellation);

        Assert.True(result.IsError);
        Assert.Contains(message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_a_failure_behind_the_tools_as_a_protocol_error_rather_than_a_tool_error()
    {
        // Nothing listens on the discard port, so Data API builder looks down.
        await using var unreachable = new McpServerFactory { DataApiBuilder = new Uri("http://127.0.0.1:9/") };
        await using var client = await unreachable.ConnectAsync(Cancellation);

        var error = await Assert.ThrowsAsync<McpProtocolException>(
            async () => await client.CallToolAsync("ticket_summary", cancellationToken: Cancellation));

        Assert.Equal(McpErrorCode.InternalError, error.ErrorCode);
        Assert.Contains("The data is unavailable.", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("other-audience")]
    [InlineData("other-key")]
    public async Task Refuses_a_request_without_a_valid_token_and_points_to_its_metadata(string? token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = token switch
        {
            null => null,
            "other-audience" => Bearer(DevelopmentTokens.ForService(McpServerFactory.SigningKey, "api", "api", Roles.ToolsCall, TimeProvider.System)),
            _ => Bearer(DevelopmentTokens.ForService("another-signing-key", "mcp", "api", Roles.ToolsCall, TimeProvider.System)),
        };

        using var response = await client.PostAsJsonAsync("/mcp", Initialize, Cancellation);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Contains("resource_metadata=", challenge.Parameter, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Roles.DataRead)]
    [InlineData(Roles.DocumentsAndData)]
    public async Task Refuses_a_caller_without_the_tools_role(string role)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Bearer(DevelopmentTokens.ForService(McpServerFactory.SigningKey, "mcp", "caller", role, TimeProvider.System));

        using var response = await client.PostAsJsonAsync("/mcp", Initialize, Cancellation);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static readonly object Initialize = new
    {
        jsonrpc = "2.0",
        id = 1,
        method = "initialize",
        @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "tests", version = "1" } },
    };

    private static AuthenticationHeaderValue Bearer(string token) => new("Bearer", token);

    [Fact]
    public async Task Keeps_the_arguments_and_the_rows_out_of_the_traces()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        await using var client = await factory.ConnectAsync(Cancellation);

        await client.CallToolAsync(
            "list_orders", new Dictionary<string, object?> { ["customer_name"] = "Maya Patel" }, cancellationToken: Cancellation);

        // The client and the server each record the call. The server's span has the version of the description. It
        // stops after the response is written, so it can arrive after the client has the result.
        var waited = Stopwatch.StartNew();
        while (!spans.Any(IsServerSpan) && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(20, Cancellation);
        }

        var tool = Assert.Single(spans, IsServerSpan);
        Assert.Equal("list_orders", tool.GetTagItem("gen_ai.tool.name"));
        Assert.Equal("1", tool.GetTagItem("agenticai.tool.version"));
        var recorded = string.Join('\n', spans.SelectMany(span =>
            span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}")
                .Concat(span.Events.SelectMany(item => item.Tags.Select(tag => $"{tag.Key}={tag.Value}")))
                .Append(span.DisplayName)));
        Assert.DoesNotContain("Maya", recorded, StringComparison.Ordinal);
        Assert.DoesNotContain("Heron", recorded, StringComparison.Ordinal);

        static bool IsServerSpan(Activity span) => span.GetTagItem("agenticai.tool.version") is not null;
    }
}

/// <summary>
/// Runs the MCP server in memory with the development sign-in, and connects as the API does, with a token for the
/// MCP server that has the Tools.Call role. Without an address for Data API builder, the data is one fake order.
/// </summary>
public sealed class McpServerFactory : WebApplicationFactory<McpServerApp::Program>
{
    public const string SigningKey = "mcp-tests-signing-key";

    public Uri? DataApiBuilder { get; init; }

    public async Task<McpClient> ConnectAsync(CancellationToken cancellationToken) =>
        await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(Server.BaseAddress, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                CreateClient(),
                ownsHttpClient: true),
            cancellationToken: cancellationToken);

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", DevelopmentTokens.ForService(SigningKey, "mcp", "api", Roles.ToolsCall, TimeProvider.System));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development")
            .UseSetting("Auth:Mode", "Development")
            .UseSetting("Auth:SigningKey", SigningKey)
            .UseSetting("Auth:ClientId", "mcp");
        if (DataApiBuilder is null)
        {
            builder.ConfigureTestServices(services => services.AddSingleton<IBusinessData>(new FakeBusinessData()));
        }
        else
        {
            builder.UseSetting("services:dab:http:0", DataApiBuilder.ToString());
        }
    }

    private sealed class FakeBusinessData : IBusinessData
    {
        public Task<Rows<Customer>> FindCustomersAsync(string name, int limit, CancellationToken cancellationToken) =>
            Task.FromResult(new Rows<Customer>([], false));

        public Task<Rows<Order>> ListOrdersAsync(string customerName, int limit, CancellationToken cancellationToken) =>
            Task.FromResult(new Rows<Order>(
                [new(1001, customerName, "Heron", "Riverside", new DateOnly(2026, 8, 3), "Day", 18m, "Completed")], false));

        public Task<Rows<Ticket>> ListTicketsAsync(
            TicketStatus? status, string? customerName, int limit, CancellationToken cancellationToken) =>
            Task.FromResult(new Rows<Ticket>([], false));

        public Task<IReadOnlyList<TicketCount>> CountTicketsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TicketCount>>([]);
    }
}
