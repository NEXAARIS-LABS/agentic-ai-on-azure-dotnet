using AgenticAi.Infrastructure.BusinessData;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgenticAi.UnitTests;

public sealed class McpDataToolsTests
{
    [Fact]
    public async Task Goes_without_the_data_tools_for_a_while_after_a_failure_then_tries_again()
    {
        var clock = new Clock();
        var factory = new FailingClients();
        await using var tools = new McpDataTools(factory, NullLoggerFactory.Instance, NullLogger<McpDataTools>.Instance, clock);

        Assert.Null(await tools.GetToolsAsync(TestContext.Current.CancellationToken));
        var attempts = factory.Attempts;
        Assert.True(attempts > 0);

        // Within 30 seconds, the chat doesn't wait for the server again.
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Null(await tools.GetToolsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(attempts, factory.Attempts);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(await tools.GetToolsAsync(TestContext.Current.CancellationToken));
        Assert.True(factory.Attempts > attempts);
    }

    [Fact]
    public async Task Tries_once_when_several_questions_arrive_together()
    {
        var factory = new FailingClients();
        await using var tools = new McpDataTools(factory, NullLoggerFactory.Instance, NullLogger<McpDataTools>.Instance, new Clock());

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => tools.GetToolsAsync(TestContext.Current.CancellationToken)));

        Assert.All(results, Assert.Null);
        var attempts = factory.Attempts;
        Assert.Null(await tools.GetToolsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(attempts, factory.Attempts);
        Assert.Equal(1, factory.Clients);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FailingClients : IHttpClientFactory
    {
        private int _attempts;
        private int _clients;

        public int Attempts => Volatile.Read(ref _attempts);

        public int Clients => Volatile.Read(ref _clients);

        public HttpClient CreateClient(string name)
        {
            Interlocked.Increment(ref _clients);
            return new(new Refusing(this)) { BaseAddress = new Uri("http://mcp/") };
        }

        private sealed class Refusing(FailingClients owner) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref owner._attempts);
                throw new HttpRequestException("Connection refused.");
            }
        }
    }
}
