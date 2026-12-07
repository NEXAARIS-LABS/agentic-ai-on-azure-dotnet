using AgenticAi.Application.Safety;

namespace AgenticAi.ApiService;

/// <summary>
/// Creates the guard when the API starts, after its settings and the classifier's checksums are checked, so the first
/// question doesn't wait for the classifier to load.
/// </summary>
internal sealed partial class GuardWarmUp(IContentGuard guard, ILogger<GuardWarmUp> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Ready(guard.Name);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(LogLevel.Information, "Content guard ready: {Guard}")]
    private partial void Ready(string guard);
}
