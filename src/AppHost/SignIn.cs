namespace AgenticAi.AppHost;

/// <summary>
/// How the services sign people in and trust each other. By default, the labelled development users and a signing key
/// generated for each run. With Auth:Mode set to Entra, the app registrations that infra/entra/setup.ps1 created: their
/// ids and secrets are read from this project's user-secrets, never from a file in the repo. See decision 21.
/// </summary>
internal sealed class SignIn
{
    // The web app's address with Entra ID, which the setup script registers as its redirect URI.
    public const int EntraWebPort = 5301;

    private readonly IDistributedApplicationBuilder _builder;
    private readonly IResourceBuilder<ParameterResource>? _signingKey;

    private SignIn(IDistributedApplicationBuilder builder)
    {
        _builder = builder;
        IsEntra = string.Equals(builder.Configuration["Auth:Mode"], "Entra", StringComparison.OrdinalIgnoreCase);
        if (!IsEntra)
        {
            _signingKey = builder.AddParameter(
                "development-signing-key", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true);
        }
    }

    public bool IsEntra { get; }

    /// <summary>Data API builder's settings: anonymous on this computer in development, a token with Entra ID.</summary>
    public string DabConfigFile => IsEntra ? Path.Combine("entra", "dab-config.json") : "dab-config.json";

    public static SignIn Read(IDistributedApplicationBuilder builder) => new(builder);

    /// <summary>
    /// Gives a service its sign-in settings: its own client id, which is the audience of the tokens it accepts, and the
    /// client id of the service it calls.
    /// </summary>
    /// <param name="service">"web", "api" or "mcp", as the parameters and the development tokens name them.</param>
    /// <param name="downstream">The service it calls, if any.</param>
    public void Configure<T>(IResourceBuilder<T> resource, string service, string? downstream)
        where T : IResourceWithEnvironment
    {
        if (!IsEntra)
        {
            resource.WithEnvironment("Auth__Mode", "Development")
                .WithEnvironment("Auth__SigningKey", _signingKey!)
                .WithEnvironment("Auth__ClientId", service);
            if (downstream is not null)
            {
                resource.WithEnvironment("Auth__DownstreamClientId", downstream);
            }

            return;
        }

        resource.WithEnvironment("Auth__Mode", "Entra")
            .WithEnvironment("Auth__TenantId", Parameter("entra-tenant-id", secret: true))
            .WithEnvironment("Auth__ClientId", Parameter($"entra-{service}-client-id"));
        if (service != "dab")
        {
            resource.WithEnvironment("Auth__ClientSecret", Parameter($"entra-{service}-client-secret", secret: true));
        }

        if (downstream is not null)
        {
            resource.WithEnvironment("Auth__DownstreamClientId", Parameter($"entra-{downstream}-client-id"));
        }

        // For the real-token tests, which use two test clients rather than test users. Off unless set.
        if (service == "api" && _builder.Configuration["Auth:AllowApplicationCallers"] is { } allow)
        {
            resource.WithEnvironment("Auth__AllowApplicationCallers", allow);
        }
    }

    /// <summary>With Entra ID, Data API builder checks the MCP server's tokens against the tenant and its own client id.</summary>
    public void ConfigureDab<T>(IResourceBuilder<T> dab)
        where T : IResourceWithEnvironment
    {
        if (!IsEntra)
        {
            return;
        }

        var tenant = Parameter("entra-tenant-id", secret: true);
        dab.WithEnvironment("DAB_JWT_ISSUER", ReferenceExpression.Create($"https://login.microsoftonline.com/{tenant}/v2.0"))
            .WithEnvironment("DAB_JWT_AUDIENCE", Parameter("entra-dab-client-id"));
    }

    // One parameter per name, shared by every service that needs it.
    private IResourceBuilder<ParameterResource> Parameter(string name, bool secret = false) =>
        _builder.Resources.OfType<ParameterResource>().SingleOrDefault(parameter => parameter.Name == name) is { } existing
            ? _builder.CreateResourceBuilder(existing)
            : _builder.AddParameter(name, secret);
}
