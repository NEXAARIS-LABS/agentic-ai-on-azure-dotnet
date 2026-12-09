using AgenticAi.Identity;

namespace AgenticAi.Web;

/// <summary>What the API says about the signed-in user's chat role.</summary>
public enum RoleState
{
    /// <summary>The API couldn't be asked, so the page doesn't know. It lets the person ask, and the API decides.</summary>
    Unknown,

    DocumentsAndData,

    DocumentsOnly,

    /// <summary>The API answered, and the user has no chat role.</summary>
    None,
}

/// <summary>
/// Asks the API once per request which role it grants the signed-in user, so that the header and the page share one
/// answer. The role the API grants is the one it enforces.
/// </summary>
internal sealed partial class AccountRole(ChatApi api, ILogger<AccountRole> logger)
{
    private Task<RoleState>? _lookup;

    public Task<RoleState> GetAsync() => _lookup ??= LookUpAsync();

    private async Task<RoleState> LookUpAsync()
    {
        try
        {
            return Read(await api.GetRoleAsync(ChatApi.RoleTimeout, CancellationToken.None));
        }
        catch (Exception exception)
        {
            LogRoleUnknown(logger, exception);
            return RoleState.Unknown;
        }
    }

    internal static RoleState Read(string? role) => role switch
    {
        Roles.DocumentsAndData => RoleState.DocumentsAndData,
        Roles.DocumentsOnly => RoleState.DocumentsOnly,
        _ => RoleState.None,
    };

    /// <summary>The words the page uses for a role.</summary>
    public static string Describe(RoleState role) => role switch
    {
        RoleState.DocumentsAndData => "Documents and data",
        RoleState.DocumentsOnly => "Documents only",
        RoleState.None => "No chat role",
        _ => "Role unknown",
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "The API couldn't say which role the signed-in user has.")]
    private static partial void LogRoleUnknown(ILogger logger, Exception exception);
}
