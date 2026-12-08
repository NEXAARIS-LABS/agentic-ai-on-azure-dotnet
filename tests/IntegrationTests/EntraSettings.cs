using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;

namespace AgenticAi.IntegrationTests;

/// <summary>The ids and secrets that setup.ps1 wrote to the AppHost's user-secrets.</summary>
public sealed class EntraSettings
{
    private EntraSettings(IConfiguration configuration)
    {
        TenantId = configuration["Parameters:entra-tenant-id"]!;
        ApiClientId = configuration["Parameters:entra-api-client-id"]!;
        DocumentsAndData = new(configuration["EntraTests:DocumentsAndData:ClientId"]!, configuration["EntraTests:DocumentsAndData:ClientSecret"]!);
        DocumentsOnly = new(configuration["EntraTests:DocumentsOnly:ClientId"]!, configuration["EntraTests:DocumentsOnly:ClientSecret"]!);
        Api = new(ApiClientId, configuration["Parameters:entra-api-client-secret"] ?? "");
        McpClientId = configuration["Parameters:entra-mcp-client-id"] ?? "";
        DabClientId = configuration["Parameters:entra-dab-client-id"] ?? "";
    }

    public string TenantId { get; }

    public string ApiClientId { get; }

    public TestClient DocumentsAndData { get; }

    public TestClient DocumentsOnly { get; }

    /// <summary>The API's own credentials, with which it calls the MCP server.</summary>
    public TestClient Api { get; }

    public string McpClientId { get; }

    public string DabClientId { get; }

    /// <summary>The settings, or a skip if setup.ps1 hasn't been run on this computer.</summary>
    public static EntraSettings RequireConfigured()
    {
        var settings = TryRead();
        Assert.SkipWhen(settings is null, NotConfigured);
        return settings!;
    }

    /// <summary>The settings, or null if setup.ps1 hasn't been run on this computer.</summary>
    public static EntraSettings? TryRead()
    {
        var configuration = new ConfigurationBuilder().AddUserSecrets("agentic-ai-on-azure-dotnet").Build();
        string[] needed =
        [
            "Parameters:entra-tenant-id", "Parameters:entra-api-client-id",
            "EntraTests:DocumentsAndData:ClientId", "EntraTests:DocumentsAndData:ClientSecret",
            "EntraTests:DocumentsOnly:ClientId", "EntraTests:DocumentsOnly:ClientSecret",
            "Parameters:entra-api-client-secret", "Parameters:entra-mcp-client-id", "Parameters:entra-dab-client-id",
        ];
        return needed.Any(key => string.IsNullOrEmpty(configuration[key])) ? null : new EntraSettings(configuration);
    }

    public const string NotConfigured = "Entra ID isn't set up on this computer. Run infra/entra/setup.ps1 to create the app registrations.";

    /// <summary>An application token from a client for a resource app, as Entra ID issues it.</summary>
    public async Task<string> TokenAsync(TestClient client, string resourceClientId)
    {
        var token = await Credential(client).GetTokenAsync(new TokenRequestContext([$"{resourceClientId}/.default"]), TestContext.Current.CancellationToken);
        return token.Token;
    }

    /// <summary>A credential for the client, which keeps its tokens until shortly before they expire. Keep one to reuse them.</summary>
    public TokenCredential Credential(TestClient client) => new ClientSecretCredential(TenantId, client.ClientId, client.Secret);

    public sealed record TestClient(string ClientId, string Secret);
}
