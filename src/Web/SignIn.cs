using System.Security.Claims;
using AgenticAi.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Identity.Abstractions;
using MsalException = Microsoft.Identity.Client.MsalException;
using Microsoft.Identity.Web;

namespace AgenticAi.Web;

/// <summary>
/// Signs people in: with the two labelled development users by default, or with Entra ID. Either way the page then
/// calls the API with a token for the signed-in user. See decision 21.
/// </summary>
internal static partial class SignIn
{
    public const string SignInPath = "/account/sign-in";

    public static AuthOptions AddSignIn(this WebApplicationBuilder builder)
    {
        var auth = AuthSettings.Read(builder);
        if (auth.Mode is AuthMode.Development)
        {
            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(cookie =>
                {
                    cookie.LoginPath = SignInPath;
                    cookie.Cookie.Name = "agenticai-development";
                    cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
                });
            builder.Services.AddSingleton<IApiTokens, DevelopmentApiTokens>();
        }
        else
        {
            // Checked now, while the app starts: the options below are only built when sign-in is first needed.
            RequireClientCredential(auth);
            builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
                .AddMicrosoftIdentityWebApp(
                    options =>
                    {
                        options.Instance = auth.Instance;
                        options.TenantId = auth.TenantId;
                        options.ClientId = auth.ClientId;
                        UseClientCredential(options, auth);
                        options.CallbackPath = "/signin-oidc";
                        options.SignedOutCallbackPath = "/signout-callback-oidc";
                    },
                    cookie => RequireTokensForTheApi(cookie, ApiScope(auth)))
                .EnableTokenAcquisitionToCallDownstreamApi([ApiScope(auth)])
                .AddInMemoryTokenCaches();
            builder.Services.AddScoped<IApiTokens, EntraApiTokens>();
        }

        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(
            new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return auth;
    }

    /// <summary>
    /// How the web app proves who it is to Entra ID: with the client secret on a developer's computer, or in Azure with
    /// no secret at all, through a federated credential that trusts the web app's managed identity.
    /// </summary>
    internal static void UseClientCredential(MicrosoftIdentityOptions options, AuthOptions auth)
    {
        RequireClientCredential(auth);
        if (!string.IsNullOrEmpty(auth.ClientSecret))
        {
            options.ClientSecret = auth.ClientSecret;
            return;
        }

        options.ClientCredentials =
        [
            new CredentialDescription
            {
                SourceType = CredentialSource.SignedAssertionFromManagedIdentity,
                ManagedIdentityClientId = auth.ManagedIdentityClientId,
            },
        ];
    }

    /// <summary>
    /// Accepts the sign-in cookie only while the token cache can still give a token for the API. The cookie outlives the
    /// web app, because the keys that protect it are kept, but the token cache is held in memory and starts empty each
    /// time the app starts. Without this check a browser that stayed open across a restart looks signed in, yet every
    /// call to the API fails. With it, that browser is sent to sign in again, which Entra ID usually does without asking.
    /// </summary>
    internal static void RequireTokensForTheApi(CookieAuthenticationOptions cookie, string apiScope)
    {
        var earlier = cookie.Events.OnValidatePrincipal;
        cookie.Events.OnValidatePrincipal = async context =>
        {
            await earlier(context);
            if (context.Principal is null)
            {
                return;
            }

            try
            {
                var tokens = context.HttpContext.RequestServices.GetRequiredService<ITokenAcquisition>();
                await tokens.GetAccessTokenForUserAsync([apiScope], user: context.Principal);
            }
            catch (MicrosoftIdentityWebChallengeUserException)
            {
                // Entra ID has to see the user again: no account in the cache, or a refresh token it no longer accepts.
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
            catch (Exception exception) when (exception is MsalException or HttpRequestException)
            {
                // Entra ID couldn't be reached. The session stays, and the page reports the failure if a call needs it.
                LogCacheNotChecked(context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SignIn)), exception);
            }
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The token cache couldn't be checked while validating the sign-in cookie.")]
    private static partial void LogCacheNotChecked(ILogger logger, Exception exception);

    private static void RequireClientCredential(AuthOptions auth)
    {
        if (string.IsNullOrEmpty(auth.ClientSecret) && string.IsNullOrEmpty(auth.ManagedIdentityClientId))
        {
            throw new InvalidOperationException(
                "With Entra ID the web app needs Auth:ClientSecret on a developer's computer, or Auth:ManagedIdentityClientId in Azure.");
        }
    }

    /// <summary>The delegated scope for the API, which only the API's app registration defines.</summary>
    public static string ApiScope(AuthOptions auth) => $"api://{auth.DownstreamClientId}/{Roles.ChatScope}";

    public static void MapSignIn(this WebApplication app, AuthOptions auth)
    {
        var account = app.MapGroup("/account").AllowAnonymous();
        if (auth.Mode is AuthMode.Development)
        {
            account.MapPost("/development-sign-in", async ([FromForm] string user, HttpContext context) =>
            {
                var chosen = DevelopmentUser.All.SingleOrDefault(candidate => candidate.Id == user);
                if (chosen is null)
                {
                    return Results.BadRequest();
                }

                var identity = new ClaimsIdentity(
                    [
                        new Claim(Roles.ObjectIdClaim, chosen.Id),
                        new Claim(Roles.NameClaim, chosen.Name),
                        new Claim(Roles.RoleClaim, chosen.Role),
                    ],
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    Roles.NameClaim,
                    Roles.RoleClaim);
                await context.SignInAsync(new ClaimsPrincipal(identity));
                return Results.LocalRedirect("/");
            });
        }
        else
        {
            account.MapGet("/entra-sign-in", () => Results.Challenge(
                new AuthenticationProperties { RedirectUri = "/" }, [OpenIdConnectDefaults.AuthenticationScheme]));
        }

        account.MapPost("/sign-out", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (auth.Mode is AuthMode.Entra)
            {
                await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties { RedirectUri = "/" });
                return Results.Empty;
            }

            return Results.LocalRedirect(SignInPath);
        });
    }
}

/// <summary>Gets a token for the API on behalf of the signed-in user.</summary>
internal interface IApiTokens
{
    Task<string> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
}

/// <summary>Signs a development token for the chosen development user, with the generated key.</summary>
internal sealed class DevelopmentApiTokens(Microsoft.Extensions.Options.IOptions<AuthOptions> options, TimeProvider time) : IApiTokens
{
    public Task<string> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var id = user.FindFirst(Roles.ObjectIdClaim)?.Value;
        var chosen = DevelopmentUser.All.SingleOrDefault(candidate => candidate.Id == id)
            ?? throw new SignInRequiredException(new InvalidOperationException("The development user wasn't recognised."));
        var settings = options.Value;
        return Task.FromResult(DevelopmentTokens.ForUser(settings.SigningKey!, settings.DownstreamClientId!, chosen, time));
    }
}

/// <summary>Gets a token from Entra ID for the API's scope, from the signed-in user's token cache.</summary>
internal sealed class EntraApiTokens(ITokenAcquisition tokens, Microsoft.Extensions.Options.IOptions<AuthOptions> options) : IApiTokens
{
    public Task<string> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        tokens.GetAccessTokenForUserAsync([SignIn.ApiScope(options.Value)], user: user);
}
