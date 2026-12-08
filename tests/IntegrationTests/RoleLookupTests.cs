extern alias WebApp;

using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using WebApp::AgenticAi.Web;

namespace AgenticAi.IntegrationTests;

/// <summary>The page waits for the role lookup before it renders, so a stalled API mustn't hold it up.</summary>
public sealed class RoleLookupTests
{
    [Fact]
    public async Task Gives_up_on_an_api_that_never_answers()
    {
        var api = new ChatApi(
            new HttpClient(new NeverAnswers()) { BaseAddress = new Uri("http://api"), Timeout = Timeout.InfiniteTimeSpan },
            new SignedIn(),
            new SomeToken());

        var started = TimeProvider.System.GetTimestamp();
        await Assert.ThrowsAsync<TimeoutException>(() => api.GetRoleAsync(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));

        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Is_cancelled_rather_than_timed_out_when_the_caller_cancels()
    {
        var api = new ChatApi(new HttpClient(new NeverAnswers()) { BaseAddress = new Uri("http://api") }, new SignedIn(), new SomeToken());
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.GetRoleAsync(TimeSpan.FromMinutes(1), cancel.Token));
    }

    [Theory]
    [InlineData("https://gateway.example.test/agents", "https://gateway.example.test/agents/account")]
    [InlineData("https://gateway.example.test/agents/", "https://gateway.example.test/agents/account")]
    [InlineData(null, "https+http://api/account")]
    public async Task Asks_the_api_under_the_address_path(string? configured, string expected)
    {
        var recorder = new RecordsTheAddress();
        var api = new ChatApi(new HttpClient(recorder) { BaseAddress = ChatApi.BaseAddress(configured) }, new SignedIn(), new SomeToken());

        Assert.Equal("someone", await api.GetRoleAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(expected, recorder.Asked?.ToString());
    }

    private sealed class RecordsTheAddress : HttpMessageHandler
    {
        public Uri? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { role = "someone" }) });
        }
    }

    private sealed class NeverAnswers : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable.");
        }
    }

    private sealed class SignedIn : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "someone")], "test"))));
    }

    private sealed class SomeToken : IApiTokens
    {
        public Task<string> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken) => Task.FromResult("token");
    }
}
