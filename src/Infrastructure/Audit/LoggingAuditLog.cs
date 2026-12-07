using AgenticAi.Application.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgenticAi.Infrastructure.Audit;

/// <summary>
/// Writes each tool call as a structured log record in the "AgenticAi.Audit" category. Locally it reaches the Aspire
/// dashboard; in Azure, Log Analytics, where it can be kept and queried apart from the application logs. It holds the
/// user's id, the tool, the time, the count and the outcome, and nothing else.
/// </summary>
internal sealed partial class LoggingAuditLog(ILoggerFactory loggers) : IAuditLog
{
    public const string Category = "AgenticAi.Audit";

    private readonly ILogger _logger = loggers.CreateLogger(Category);

    public void Record(ToolAudit entry) => Log(_logger, entry.UserId, entry.Tool, entry.At, entry.Count, entry.Outcome);

    [LoggerMessage(EventId = 5001, EventName = "ToolCall", Level = LogLevel.Information,
        Message = "Tool call. User {UserId}, tool {Tool}, at {At:O}, count {Count}, outcome {Outcome}.")]
    private static partial void Log(ILogger logger, string userId, string tool, DateTimeOffset at, int? count, ToolOutcome outcome);
}

public static class AuditRegistration
{
    public static IServiceCollection AddAuditLog(this IServiceCollection services) =>
        services.AddSingleton<IAuditLog, LoggingAuditLog>();
}
