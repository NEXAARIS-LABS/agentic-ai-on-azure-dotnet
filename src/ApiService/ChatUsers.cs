using System.Security.Claims;
using AgenticAi.Application;
using AgenticAi.Identity;

namespace AgenticAi.ApiService;

/// <summary>Turns a checked token into the user who is asking, with the tools their role allows.</summary>
internal static class ChatUsers
{
    public const string Policy = "chat";

    /// <summary>
    /// The user behind a token, or null if they may not chat: a token without either chat role, a user token without
    /// the API's scope, or an application's own token when those aren't allowed.
    /// </summary>
    public static ChatUser? From(ClaimsPrincipal principal, bool allowApplicationCallers)
    {
        if (principal.Identity?.IsAuthenticated is not true)
        {
            return null;
        }

        // A token an application got for itself has roles but no scopes.
        var scopes = principal.FindFirst(Roles.ScopeClaim)?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var permitted = scopes.Length == 0 ? allowApplicationCallers : scopes.Contains(Roles.ChatScope, StringComparer.Ordinal);
        var id = principal.FindFirst(Roles.ObjectIdClaim)?.Value ?? principal.FindFirst("sub")?.Value;
        if (!permitted || string.IsNullOrEmpty(id))
        {
            return null;
        }

        return principal.IsInRole(Roles.DocumentsAndData) ? new ChatUser(id, ToolAccess.DocumentsAndData)
            : principal.IsInRole(Roles.DocumentsOnly) ? new ChatUser(id, ToolAccess.DocumentsOnly)
            : null;
    }

    /// <summary>The partition for the rate limit: the user's id, or one shared partition for requests without one.</summary>
    public static string PartitionOf(ClaimsPrincipal principal) =>
        principal.FindFirst(Roles.ObjectIdClaim)?.Value ?? principal.FindFirst("sub")?.Value ?? "";
}
