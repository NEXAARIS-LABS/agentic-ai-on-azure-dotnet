namespace AgenticAi.Identity;

/// <summary>
/// The app roles. Each is defined on an app registration in infra/entra and checked in code, never in a prompt.
/// </summary>
public static class Roles
{
    /// <summary>A user who may use document search and the customer, hire and ticket data.</summary>
    public const string DocumentsAndData = "Chat.DocumentsAndData";

    /// <summary>A user who may use document search only.</summary>
    public const string DocumentsOnly = "Chat.DocumentsOnly";

    /// <summary>The API, which alone may call the MCP server's tools.</summary>
    public const string ToolsCall = "Tools.Call";

    /// <summary>The MCP server, which alone may read the views through Data API builder.</summary>
    public const string DataRead = "Data.Read";

    /// <summary>The delegated scope the web app asks for when it calls the API for a signed-in user.</summary>
    public const string ChatScope = "access_as_user";

    /// <summary>The claims Entra ID and the development tokens use.</summary>
    public const string RoleClaim = "roles";

    public const string ScopeClaim = "scp";

    public const string ObjectIdClaim = "oid";

    public const string NameClaim = "name";
}
