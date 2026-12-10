using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AgenticAi.Identity;

/// <summary>
/// Tokens for the development sign-in, signed with a key that Aspire generates for each run. They have the same claims
/// as Entra ID's, so the API and the MCP server check them with the same code. Never used outside development.
/// </summary>
public static class DevelopmentTokens
{
    public const string Issuer = "agenticai-development";

    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    /// <summary>A 256-bit key derived from the generated secret, whatever its length.</summary>
    public static SymmetricSecurityKey Key(string secret) => new(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>A token for a user, as Entra ID issues for the web app when it calls the API.</summary>
    public static string ForUser(string secret, string audience, DevelopmentUser user, TimeProvider time) =>
        Create(secret, audience, user.Id, user.Name, [user.Role], Roles.ChatScope, time);

    /// <summary>A token for a service calling another, as Entra ID issues to an app with an app role.</summary>
    public static string ForService(string secret, string audience, string service, string role, TimeProvider time) =>
        Create(secret, audience, service, service, [role], null, time);

    private static string Create(
        string secret, string audience, string subject, string name, string[] roles, string? scope, TimeProvider time)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = subject,
            [Roles.ObjectIdClaim] = subject,
            [Roles.NameClaim] = name,
            [Roles.RoleClaim] = roles,
        };
        if (scope is not null)
        {
            claims[Roles.ScopeClaim] = scope;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + Lifetime,
            SigningCredentials = new SigningCredentials(Key(secret), SecurityAlgorithms.HmacSha256),
        });
    }
}

/// <summary>One of the two development users, each with one role, the initials the header shows and what it may do.</summary>
public sealed record DevelopmentUser(string Id, string Name, string Role, string Initials = "", string Description = "")
{
    public static readonly DevelopmentUser DocumentsAndData = new(
        "development-documents-and-data",
        "Development user: documents and data",
        Roles.DocumentsAndData,
        "DD",
        "May search the documents and use the customer, hire and ticket data.");

    public static readonly DevelopmentUser DocumentsOnly = new(
        "development-documents-only",
        "Development user: documents only",
        Roles.DocumentsOnly,
        "DO",
        "May search the documents only.");

    public static IReadOnlyList<DevelopmentUser> All { get; } = [DocumentsAndData, DocumentsOnly];
}
