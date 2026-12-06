using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AgenticAi.IntegrationTests;
using Aspire.Hosting.Testing;

namespace AgenticAi.DataTests;

/// <summary>
/// The data chain started by the AppHost with Entra ID: the MCP server takes only the API's token, and Data API builder
/// only the MCP server's. Uses the app registrations from infra/entra/setup.ps1, so it is skipped where they don't exist.
/// </summary>
[CollectionDefinition]
public sealed class EntraDataChain : ICollectionFixture<EntraDataApp>;

/// <inheritdoc cref="EntraDataChain" />
public sealed class EntraDataApp : DataApp
{
    public EntraSettings? Entra { get; private set; }

    protected override string[] Arguments => ["--Auth:Mode=Entra"];

    public override async ValueTask InitializeAsync()
    {
        Entra = EntraSettings.TryRead();
        if (Entra is null)
        {
            SkipReason = EntraSettings.NotConfigured;
            return;
        }

        await base.InitializeAsync();
    }
}

[Collection<EntraDataChain>]
public class EntraDataChainTests(EntraDataApp data)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_api_calls_a_tool_and_the_mcp_server_reads_through_data_api_builder_with_its_own_token()
    {
        _ = data.App;
        var entra = data.Entra!;
        await using var client = await data.ConnectAsync(await entra.TokenAsync(entra.Api, entra.McpClientId), Cancellation);

        var result = await client.CallToolAsync(
            "list_orders", new Dictionary<string, object?> { ["customer_name"] = "Maya Patel" }, cancellationToken: Cancellation);

        Assert.NotEqual(true, result.IsError);
        Assert.True(result.StructuredContent!.Value.GetProperty("rowCount").GetInt32() > 0);
    }

    [Fact]
    public async Task The_mcp_server_refuses_a_token_without_the_tools_role()
    {
        _ = data.App;
        var entra = data.Entra!;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await entra.TokenAsync(entra.DocumentsAndData, entra.McpClientId));

        using var response = await http.PostAsync(
            new Uri(data.App.GetEndpoint("mcp", "http"), "/mcp"),
            new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/list" }), Encoding.UTF8, "application/json"),
            Cancellation);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Data_api_builder_refuses_a_request_without_the_mcp_servers_role(bool withToken)
    {
        _ = data.App;
        var entra = data.Entra!;
        using var http = new HttpClient { BaseAddress = data.DataApiBuilder };
        if (withToken)
        {
            // A real token for Data API builder, but from a client that doesn't hold Data.Read.
            http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", await entra.TokenAsync(entra.DocumentsAndData, entra.DabClientId));
            http.DefaultRequestHeaders.Add("X-MS-API-ROLE", "Data.Read");
        }

        using var response = await http.GetAsync("api/Customers", Cancellation);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }
}
