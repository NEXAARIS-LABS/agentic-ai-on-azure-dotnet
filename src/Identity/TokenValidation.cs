using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace AgenticAi.Identity;

public static class TokenValidation
{
    /// <summary>
    /// Requires a bearer token for this service's audience: from Entra ID, or in development one signed with the
    /// generated key. Roles come from the "roles" claim, as Entra ID sends them.
    /// </summary>
    public static AuthenticationBuilder AddTokenValidation(this IHostApplicationBuilder builder)
    {
        var options = AuthSettings.Read(builder);
        return builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                if (options.Mode is AuthMode.Development)
                {
                    jwt.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidIssuer = DevelopmentTokens.Issuer,
                        ValidAudience = options.ClientId,
                        IssuerSigningKey = DevelopmentTokens.Key(options.SigningKey!),
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    };
                }
                else
                {
                    // Version 2 tokens, as the app registrations ask for: the audience is the client id.
                    jwt.Authority = options.Authority;
                    jwt.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidAudience = options.ClientId,
                        ValidIssuer = options.Authority,
                    };
                }

                jwt.TokenValidationParameters.RoleClaimType = Roles.RoleClaim;
                jwt.TokenValidationParameters.NameClaimType = Roles.NameClaim;
            });
    }
}

/// <summary>Reads and checks the "Auth" section, so that a service with missing settings stops at start-up.</summary>
public static class AuthSettings
{
    public static AuthOptions Read(IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(AuthOptions.Section);
        builder.Services.Configure<AuthOptions>(section);
        var options = section.Get<AuthOptions>() ?? new AuthOptions();
        Check(options, builder.Environment);
        return options;
    }

    internal static void Check(AuthOptions options, IHostEnvironment environment)
    {
        if (options.Mode is AuthMode.Development)
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "The development sign-in only runs in the Development environment. Set Auth:Mode to Entra.");
            }

            Require(options.SigningKey, "Auth:SigningKey");
            Require(options.ClientId, "Auth:ClientId");
            return;
        }

        Require(options.TenantId, "Auth:TenantId");
        Require(options.ClientId, "Auth:ClientId");
    }

    private static void Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{name} must be set. The AppHost sets it; see the README.");
        }
    }
}
