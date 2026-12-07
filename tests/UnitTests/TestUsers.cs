using AgenticAi.Application;

namespace AgenticAi.UnitTests;

/// <summary>Users for tests, one with each level of access.</summary>
public static class TestUsers
{
    public static readonly ChatUser DocumentsAndData = new("user-1", ToolAccess.DocumentsAndData);

    public static readonly ChatUser DocumentsOnly = new("user-2", ToolAccess.DocumentsOnly);

    /// <summary>Another user with full access, for checks that one user can't reach another's data.</summary>
    public static readonly ChatUser Other = new("user-3", ToolAccess.DocumentsAndData);
}
