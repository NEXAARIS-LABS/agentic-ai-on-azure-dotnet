extern alias WebApp;

using AgenticAi.Identity;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;
using WebApp::AgenticAi.Web;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// How the web app proves who it is to Entra ID: a client secret on a developer's computer, and in Azure a federated
/// credential from its managed identity, with no secret. The ids are made up; nothing calls Entra ID.
/// </summary>
public sealed class WebSignInTests
{
    private const string TenantId = "11111111-1111-1111-1111-111111111111";
    private const string ClientId = "22222222-2222-2222-2222-222222222222";
    private const string IdentityClientId = "33333333-3333-3333-3333-333333333333";

    [Fact]
    public void Uses_the_client_secret_when_there_is_one()
    {
        var options = new MicrosoftIdentityOptions();

        SignIn.UseClientCredential(options, new AuthOptions { ClientSecret = "made-up", ManagedIdentityClientId = IdentityClientId });

        Assert.Equal("made-up", options.ClientSecret);
        Assert.Null(options.ClientCredentials);
    }

    [Fact]
    public void Uses_the_managed_identity_and_no_secret_in_azure()
    {
        var options = new MicrosoftIdentityOptions();

        SignIn.UseClientCredential(options, new AuthOptions { ManagedIdentityClientId = IdentityClientId });

        var credential = Assert.Single(options.ClientCredentials!);
        Assert.Equal(CredentialSource.SignedAssertionFromManagedIdentity, credential.SourceType);
        Assert.Equal(IdentityClientId, credential.ManagedIdentityClientId);
        Assert.Null(options.ClientSecret);
    }

    [Fact]
    public void Refuses_to_start_with_neither()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => SignIn.UseClientCredential(new MicrosoftIdentityOptions(), new AuthOptions()));

        Assert.Contains("Auth:ManagedIdentityClientId", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_web_app_does_not_start_with_entra_and_neither_credential()
    {
        using var factory = WebAppWithEntra(identityClientId: null);

        var failure = Assert.ThrowsAny<Exception>(() => factory.Services);

        Assert.Contains(Chain(failure), inner => inner.Message.Contains("Auth:ManagedIdentityClientId", StringComparison.Ordinal));
    }

    [Fact]
    public void The_web_app_signs_in_with_its_managed_identity_when_configured_as_in_azure()
    {
        using var factory = WebAppWithEntra(IdentityClientId);

        var options = factory.Services.GetRequiredService<IOptionsMonitor<MicrosoftIdentityOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);

        Assert.Null(options.ClientSecret);
        Assert.Equal(CredentialSource.SignedAssertionFromManagedIdentity, Assert.Single(options.ClientCredentials!).SourceType);
    }

    // The web app as in Azure: Entra sign-in, with no client secret.
    private static WebApplicationFactory<WebApp::Program> WebAppWithEntra(string? identityClientId) =>
        new WebApplicationFactory<WebApp::Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production")
                .UseSetting("Auth:Mode", "Entra")
                .UseSetting("Auth:TenantId", TenantId)
                .UseSetting("Auth:ClientId", ClientId)
                .UseSetting("Auth:DownstreamClientId", "44444444-4444-4444-4444-444444444444")
                .UseSetting("services:api:http:0", "http://localhost");
            if (identityClientId is not null)
            {
                host.UseSetting("Auth:ManagedIdentityClientId", identityClientId);
            }
        });

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            yield return exception;
        }
    }
}
