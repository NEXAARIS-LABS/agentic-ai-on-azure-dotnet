using System.Net.Http.Headers;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AgenticAi.Identity;

/// <summary>
/// Gets this service's own token for the service it calls: from Entra ID with a client secret on a developer's
/// computer or a managed identity in Azure, or in development one signed with the generated key.
/// </summary>
public sealed class ServiceTokens(IOptions<AuthOptions> options, TimeProvider time)
{
    private readonly Lazy<TokenCredential?> _credential = new(() => CreateCredential(options.Value));

    /// <param name="role">The app role the token carries in development. In Entra ID it comes from the role assignment.</param>
    public async ValueTask<string> GetAsync(string role, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var audience = settings.DownstreamClientId
            ?? throw new InvalidOperationException("Auth:DownstreamClientId must be set to call another service.");
        if (settings.Mode is AuthMode.Development)
        {
            return DevelopmentTokens.ForService(settings.SigningKey!, audience, settings.ClientId!, role, time);
        }

        // Azure.Identity caches the token until shortly before it expires.
        var token = await _credential.Value!.GetTokenAsync(new TokenRequestContext([$"{audience}/.default"]), cancellationToken);
        return token.Token;
    }

    private static TokenCredential? CreateCredential(AuthOptions settings) => settings.Mode switch
    {
        AuthMode.Development => null,
        _ when !string.IsNullOrEmpty(settings.ClientSecret) => new ClientSecretCredential(settings.TenantId, settings.ClientId, settings.ClientSecret),
        _ => new ManagedIdentityCredential(
            string.IsNullOrEmpty(settings.ManagedIdentityClientId)
                ? ManagedIdentityId.SystemAssigned
                : ManagedIdentityId.FromUserAssignedClientId(settings.ManagedIdentityClientId)),
    };
}

/// <summary>Adds this service's token to every request an HTTP client sends.</summary>
internal sealed class ServiceTokenHandler(ServiceTokens tokens, string role) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAsync(role, cancellationToken));
        return await base.SendAsync(request, cancellationToken);
    }
}

public static class ServiceTokenRegistration
{
    /// <summary>Sends this service's own token, with the given app role, to the service the client calls.</summary>
    public static IHttpClientBuilder AddServiceToken(this IHttpClientBuilder http, string role)
    {
        http.Services.TryAddSingleton<ServiceTokens>();
        http.Services.TryAddSingleton(TimeProvider.System);
        return http.AddHttpMessageHandler(provider => new ServiceTokenHandler(provider.GetRequiredService<ServiceTokens>(), role));
    }
}
