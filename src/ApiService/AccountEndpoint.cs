using System.Security.Claims;
using AgenticAi.Application;
using AgenticAi.Identity;
using Microsoft.Extensions.Options;

namespace AgenticAi.ApiService;

/// <param name="Role">The chat role the API grants the caller, or null if it grants none.</param>
internal sealed record AccountResponse(string? Role);

internal static class AccountEndpoint
{
    /// <summary>
    /// Says which chat role the API grants the caller, so the page shows the role that is enforced. With Entra ID the
    /// web app's own sign-in token doesn't carry the API's roles, which are defined on the API's app registration. Any
    /// signed-in caller may ask, and it doesn't count towards the rate limit.
    /// </summary>
    public static void MapAccount(this IEndpointRouteBuilder routes) =>
        routes.MapGet("/account", (ClaimsPrincipal principal, IOptions<AuthOptions> auth) =>
                new AccountResponse(ChatUsers.From(principal, auth.Value.AllowApplicationCallers)?.Access switch
                {
                    ToolAccess.DocumentsAndData => Roles.DocumentsAndData,
                    ToolAccess.DocumentsOnly => Roles.DocumentsOnly,
                    _ => null,
                }))
            .RequireAuthorization();
}
