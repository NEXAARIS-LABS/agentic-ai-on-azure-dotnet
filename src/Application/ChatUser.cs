namespace AgenticAi.Application;

/// <summary>Which tools a user may have offered to the model. Decided by their role, never by a prompt.</summary>
public enum ToolAccess
{
    /// <summary>Document search only. The data tools are never offered, and the MCP server isn't contacted.</summary>
    DocumentsOnly,

    /// <summary>Document search and the customer, hire and ticket data tools.</summary>
    DocumentsAndData,
}

/// <summary>The signed-in user, or test client, who is asking.</summary>
/// <param name="Id">A stable id from the token, such as Entra ID's object id. Never a name or an email address.</param>
public sealed record ChatUser(string Id, ToolAccess Access)
{
    public bool MayUseData => Access is ToolAccess.DocumentsAndData;
}
