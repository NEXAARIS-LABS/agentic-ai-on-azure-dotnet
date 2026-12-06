namespace AgenticAi.Application.Tools;

public enum ToolOutcome
{
    Succeeded,
    Failed,

    /// <summary>The user's role doesn't allow the tool.</summary>
    Refused,
}

/// <summary>
/// One tool call, for the audit trail: who, which tool, when, and how many rows or passages came back. Never the
/// arguments or the results, which may hold personal data.
/// </summary>
/// <param name="UserId">The user's id from their token, as in <see cref="ChatUser.Id"/>.</param>
/// <param name="Count">Rows or passages returned. Null if the call failed or was refused.</param>
public sealed record ToolAudit(string UserId, string Tool, DateTimeOffset At, int? Count, ToolOutcome Outcome);

/// <summary>Where tool calls are recorded for audit.</summary>
public interface IAuditLog
{
    void Record(ToolAudit entry);
}

/// <summary>
/// Who is calling the tools of one reply, where their calls are recorded, and the guard that checks what they return
/// before the model sees it.
/// </summary>
internal sealed record ToolContext(ChatUser User, IAuditLog Audit, TimeProvider Time, Safety.IContentGuard? Guard = null)
{
    public Safety.IContentGuard Checks => Guard ?? Safety.NoGuard.Instance;

    public void Record(string tool, int? count, ToolOutcome outcome) =>
        Audit.Record(new ToolAudit(User.Id, tool, Time.GetUtcNow(), count, outcome));
}

/// <summary>Records nothing. For tests that don't look at the audit trail.</summary>
internal sealed class NoAuditLog : IAuditLog
{
    public static readonly NoAuditLog Instance = new();

    public void Record(ToolAudit entry)
    {
    }
}
