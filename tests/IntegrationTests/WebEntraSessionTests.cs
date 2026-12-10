extern alias WebApp;

using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Web;
using AgenticAi.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using WebApp::AgenticAi.Web;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// The web page's path to the API with Entra ID, as far as it runs without a person signing in: the sign-in cookie, the
/// token cache, the sign-in request and the call to the API. The ids are made up, the sign-in service's address is a
/// stand-in, and nothing calls Entra ID. The sign-in itself needs a person and stays a manual check: see the runbook.
/// </summary>
public sealed class WebEntraSessionTests
{
    private const string TenantId = "11111111-1111-1111-1111-111111111111";
    private const string ClientId = "22222222-2222-2222-2222-222222222222";
    private const string ApiClientId = "44444444-4444-4444-4444-444444444444";
    private const string SignInAddress = "https://sign-in.example.test/authorize";
    private const string SignInName = "made-up.user@example.test";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cookie_from_before_a_restart_sends_the_browser_to_sign_in_again()
    {
        // The token cache is held in memory, so after a restart it is empty while the browser's cookie is still valid.
        var api = new RecordsCalls();
        await using var factory = WebAppWithEntra(api);
        using var http = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", SignInCookie(factory));
        using var response = await http.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.Equal(SignInAddress, location.GetLeftPart(UriPartial.Path));

        // Signing in again asks for the API's scope, so that the token cache can give a token for it afterwards.
        var scopes = HttpUtility.ParseQueryString(location.Query)["scope"]!.Split(' ');
        Assert.Contains(SignIn.ApiScope(new AuthOptions { DownstreamClientId = ApiClientId }), scopes);
        Assert.Contains("offline_access", scopes);

        // The old cookie is removed, and the API was never called without a token.
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie =>
            cookie.StartsWith(".AspNetCore.Cookies=;", StringComparison.Ordinal) && cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task A_session_whose_token_is_in_the_cache_reaches_the_api_with_it()
    {
        var api = new RecordsCalls();
        await using var factory = WebAppWithEntra(api, services =>
            services.AddSingleton(DispatchProxy.Create<ITokenAcquisition, TokenInTheCache>()));
        using var http = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", SignInCookie(factory));
        using var response = await http.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains("Documents and data", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Role unknown", page, StringComparison.Ordinal);
        var call = Assert.Single(api.Calls);
        Assert.Equal("/account", call.Path);
        Assert.Equal($"Bearer {TokenInTheCache.Token}", call.Authorization);

        // The header shows initials, and the sign-in address only inside the account menu.
        Assert.Contains("aria-label=\"Account menu for Made-up user, MU\"", page, StringComparison.Ordinal);
        Assert.Contains(">MU</button>", page, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, System.Text.RegularExpressions.Regex.Escape(SignInName)));
        var menu = page[page.IndexOf("id=\"account-menu\"", StringComparison.Ordinal)..];
        Assert.Contains(SignInName, menu[..menu.IndexOf("</div>", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Made-up user")]
    [InlineData(null)]
    public async Task A_setting_hides_the_sign_in_address_from_the_account_menu_too(string? name)
    {
        await using var factory = WebAppWithEntra(new RecordsCalls(), services =>
            services.AddSingleton(DispatchProxy.Create<ITokenAcquisition, TokenInTheCache>()));
        await using var hidden = factory.WithWebHostBuilder(host => host.UseSetting("Header:ShowSignInAddress", "false"));
        using var http = hidden.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", SignInCookie(hidden, name));
        using var response = await http.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains(name ?? "Signed-in user", page, StringComparison.Ordinal);
        Assert.DoesNotContain(SignInName, page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_token_entra_wont_give_without_the_user_becomes_a_request_to_sign_in_again()
    {
        var api = new ChatApi(
            new HttpClient(new RecordsCalls()) { BaseAddress = new Uri("http://api") },
            new SignedIn(),
            new EntraNeedsTheUser());

        await Assert.ThrowsAsync<SignInRequiredException>(() => api.GetRoleAsync(TimeSpan.FromSeconds(10), Cancellation));
        var failure = await Assert.ThrowsAsync<SignInRequiredException>(async () =>
        {
            await foreach (var _ in api.StreamReplyAsync(null, "A question", Cancellation))
            {
            }
        });
        Assert.IsType<MicrosoftIdentityWebChallengeUserException>(failure.InnerException);
    }

    // The web app as on a developer's computer with Entra ID: a client secret, and the API at its usual address.
    private static WebApplicationFactory<WebApp::Program> WebAppWithEntra(RecordsCalls api, Action<IServiceCollection>? services = null) =>
        new WebApplicationFactory<WebApp::Program>().WithWebHostBuilder(host => host
            .UseEnvironment("Production")
            .UseSetting("Auth:Mode", "Entra")
            .UseSetting("Auth:TenantId", TenantId)
            .UseSetting("Auth:ClientId", ClientId)
            .UseSetting("Auth:ClientSecret", "made-up")
            .UseSetting("Auth:DownstreamClientId", ApiClientId)
            .UseSetting("services:api:http:0", "http://localhost")
            .ConfigureTestServices(test =>
            {
                // The sign-in service's settings, given here so that nothing fetches them from Entra ID.
                test.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
                {
                    options.Configuration = new OpenIdConnectConfiguration { AuthorizationEndpoint = SignInAddress };
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(options.Configuration);
                });
                test.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => api));
                services?.Invoke(test);
            }));

    // The cookie the web app gave a signed-in user, protected with the web app's own keys.
    private static string SignInCookie(WebApplicationFactory<WebApp::Program> factory, string? name = "Made-up user")
    {
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var identity = new ClaimsIdentity(
            [
                new Claim(Roles.ObjectIdClaim, "55555555-5555-5555-5555-555555555555"),
                new Claim("tid", TenantId),
                new Claim("preferred_username", SignInName),
                .. name is null ? Array.Empty<Claim>() : [new Claim(Roles.NameClaim, name)],
            ],
            "AuthenticationTypes.Federation",
            Roles.NameClaim,
            Roles.RoleClaim);
        var now = DateTimeOffset.UtcNow;
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity),
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                // As a real sign-in sets it: the sign-in handler accepts only a cookie that it issued.
                [".AuthScheme"] = OpenIdConnectDefaults.AuthenticationScheme,
            })
            {
                IssuedUtc = now,
                ExpiresUtc = now.AddHours(1),
            },
            CookieAuthenticationDefaults.AuthenticationScheme);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
    }

    /// <summary>Stands in for the API: records each call, and says the user has the documents and data role.</summary>
    private sealed class RecordsCalls : HttpMessageHandler
    {
        public List<(string Path, string? Authorization)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Calls)
            {
                Calls.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString()));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"role":"{{Roles.DocumentsAndData}}"}""", System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class SignedIn : Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider
    {
        public override Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new Microsoft.AspNetCore.Components.Authorization.AuthenticationState(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(Roles.ObjectIdClaim, "someone")], "test"))));
    }

    /// <summary>What the token cache does when Entra ID has to see the user again, such as after a restart.</summary>
    private sealed class EntraNeedsTheUser : IApiTokens
    {
        public Task<string> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
            throw NeedsTheUser();
    }

    internal static MicrosoftIdentityWebChallengeUserException NeedsTheUser() => new(
        new Microsoft.Identity.Client.MsalUiRequiredException("user_null", "No account or login hint was passed to the AcquireTokenSilent call."),
        ["api://made-up/scope"]);
}

/// <summary>A token cache that holds a token for the signed-in user. Every other call fails the test.</summary>
public class TokenInTheCache : DispatchProxy
{
    public const string Token = "made-up-token";

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.Name == nameof(ITokenAcquisition.GetAccessTokenForUserAsync)
            ? Task.FromResult(Token)
            : throw new NotSupportedException($"The test didn't expect {targetMethod?.Name}.");
}
