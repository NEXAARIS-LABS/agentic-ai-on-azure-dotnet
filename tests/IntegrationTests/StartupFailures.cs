using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// Keeps every exception the app logs, so a test can see why the app stopped at start-up.
/// </summary>
/// <remarks>
/// WebApplicationFactory can't always report it. The app runs on its own thread, and when its start fails,
/// <c>app.Run()</c> disposes the host and then hands the error back. Meanwhile the factory's thread asks that host for
/// a service. If the host is disposed first, the factory throws <see cref="ObjectDisposedException"/> and the real
/// error is lost. The host always logs the error before it disposes itself, so it is always kept here.
/// </remarks>
internal sealed class StartupFailures : ILoggerProvider
{
    private readonly ConcurrentQueue<Exception> _logged = new();

    /// <summary>Every exception logged so far, and every exception inside each one.</summary>
    public IEnumerable<Exception> Logged => _logged.SelectMany(Chain);

    public ILogger CreateLogger(string categoryName) => new Logger(_logged);

    public void Dispose()
    {
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        yield return exception;
        IEnumerable<Exception> inner = exception switch
        {
            AggregateException aggregate => aggregate.InnerExceptions,
            { InnerException: { } one } => [one],
            _ => [],
        };
        foreach (var child in inner.SelectMany(Chain))
        {
            yield return child;
        }
    }

    private sealed class Logger(ConcurrentQueue<Exception> logged) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null && IsEnabled(logLevel))
            {
                logged.Enqueue(exception);
            }
        }
    }
}
