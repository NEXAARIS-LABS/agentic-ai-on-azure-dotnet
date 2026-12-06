namespace AgenticAi.Identity;

public enum AuthMode
{
    /// <summary>
    /// The default. Two labelled development users, and tokens signed with a key that Aspire generates for each run.
    /// Refuses to start outside the Development environment.
    /// </summary>
    Development,

    /// <summary>Microsoft Entra ID, with the app registrations that infra/entra/setup.ps1 creates.</summary>
    Entra,
}

/// <summary>How a service signs people in, checks the tokens it receives, and gets tokens for the service it calls.</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    public AuthMode Mode { get; set; } = AuthMode.Development;

    /// <summary>Development only: the key that signs and checks tokens. Aspire generates it, so it is never in a file.</summary>
    public string? SigningKey { get; set; }

    /// <summary>Entra only: the tenant. Kept in the AppHost's user-secrets, never in the repo.</summary>
    public string? TenantId { get; set; }

    public string Instance { get; set; } = "https://login.microsoftonline.com/";

    /// <summary>
    /// This service's app registration. Tokens it accepts must be for this audience, and it uses it to get tokens for
    /// the service it calls. In development, a name such as "api".
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Entra only, on a developer's computer: the secret this service uses to get tokens for the service it calls. In
    /// Azure it is left empty and the service's managed identity is used instead.
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>Entra only, in Azure: the client id of the service's user-assigned managed identity.</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>The app registration of the service this one calls, if any: the MCP server for the API, Data API builder for the MCP server.</summary>
    public string? DownstreamClientId { get; set; }

    /// <summary>
    /// Whether the API accepts tokens that an application got for itself, with no user. Off by default. The real-token
    /// tests turn it on, because they use two test clients rather than test users.
    /// </summary>
    public bool AllowApplicationCallers { get; set; }

    public string Authority => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";
}
