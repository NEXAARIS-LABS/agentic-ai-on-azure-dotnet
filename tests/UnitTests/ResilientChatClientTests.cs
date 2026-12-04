using System.Net;
using System.Runtime.CompilerServices;
using AgenticAi.Infrastructure.Models;
using Microsoft.Extensions.AI;

namespace AgenticAi.UnitTests;

public class ResilientChatClientTests
{
    [Fact]
    public async Task Retries_when_the_model_fails_before_replying()
    {
        var inner = new FakeChatClient(_ => Fail(HttpStatusCode.ServiceUnavailable), _ => FakeChatClient.Reply("Hello"));

        Assert.Equal("Hello", await ReadAsync(inner));
        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task Does_not_retry_once_the_reply_has_started()
    {
        var inner = new FakeChatClient(_ => FakeChatClient.Reply("Hel").Concat(Fail(HttpStatusCode.ServiceUnavailable)));

        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAsync(inner));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Does_not_retry_a_request_the_model_rejects()
    {
        var inner = new FakeChatClient(_ => Fail(HttpStatusCode.BadRequest));

        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAsync(inner));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Times_out_when_the_model_stops_responding()
    {
        var inner = new FakeChatClient(Hang);

        await Assert.ThrowsAsync<TimeoutException>(() => ReadAsync(inner, TimeSpan.FromMilliseconds(50)));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Stops_when_the_caller_cancels()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        using var client = new ResilientChatClient(new FakeChatClient(Hang), TimeSpan.FromMinutes(1), TimeSpan.Zero);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync("Hello", cancellationToken: cancellation.Token));
    }

    private static async Task<string> ReadAsync(IChatClient inner, TimeSpan? timeout = null)
    {
        using var client = new ResilientChatClient(inner, timeout ?? TimeSpan.FromMinutes(1), retryDelay: TimeSpan.Zero);
        var response = await client.GetResponseAsync("Hello", cancellationToken: TestContext.Current.CancellationToken);
        return response.Text;
    }

    private static async IAsyncEnumerable<string> Fail(HttpStatusCode status)
    {
        await Task.Yield();
        throw new HttpRequestException("Failed", null, status);
#pragma warning disable CS0162 // An iterator needs a yield.
        yield break;
#pragma warning restore CS0162
    }

    private static async IAsyncEnumerable<string> Hang([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        yield break;
    }
}
