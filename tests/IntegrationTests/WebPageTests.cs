extern alias WebApp;

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// Runs the web app with the development sign-in. Its calls to the API go to the API running in memory, which shows the
/// role the API grants.
/// </summary>
public sealed class WebFactory : WebApplicationFactory<WebApp::Program>
{
    private readonly ApiFactory api = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("Auth:Mode", "Development")
            .UseSetting("Auth:SigningKey", ApiFactory.SigningKey)
            .UseSetting("Auth:ClientId", "web")
            .UseSetting("Auth:DownstreamClientId", "api")
            .UseSetting("services:api:http:0", "http://localhost")
            .ConfigureTestServices(services => services.ConfigureHttpClientDefaults(client =>
                client.ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler())));

    public override async ValueTask DisposeAsync()
    {
        await api.DisposeAsync();
        await base.DisposeAsync();
    }
}

/// <summary>Reads the pages as the server first sends them, before the browser connects.</summary>
public partial class WebPageTests(WebFactory factory) : IClassFixture<WebFactory>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sends_someone_who_isnt_signed_in_to_the_sign_in_page()
    {
        using var http = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await http.GetAsync("/", Cancellation);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/account/sign-in", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Labels_the_development_sign_in_and_offers_one_user_for_each_role()
    {
        using var http = factory.CreateClient();

        var page = await http.GetStringAsync("/account/sign-in", Cancellation);

        Assert.Contains("Development sign-in, not for production.", page, StringComparison.Ordinal);
        Assert.Contains("Development user: documents and data", page, StringComparison.Ordinal);
        Assert.Contains("Development user: documents only", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_what_the_answers_come_from_and_who_is_signed_in_once_signed_in()
    {
        using var http = factory.CreateClient();

        var page = await SignInAsync(http, "development-documents-only");

        Assert.Contains("Answers come only from its sample documents and its customer, hire and ticket data.", page, StringComparison.Ordinal);
        Assert.Contains("Signed in as Development user: documents only (documents only)", page, StringComparison.Ordinal);
        Assert.Contains("Development sign-in, not for production.", page, StringComparison.Ordinal);

        // ARIA needs "true" or "false" in lower case. Blazor writes a C# bool as "True" or "False".
        Assert.Contains("aria-busy=\"false\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-busy=\"False\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_a_user_who_isnt_one_of_the_development_users()
    {
        using var http = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await PostSignInAsync(http, "someone-else");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Posts the sign-in form as a browser would, with its antiforgery token, and returns the chat page.
    private static async Task<string> SignInAsync(HttpClient http, string user)
    {
        using var response = await PostSignInAsync(http, user);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(Cancellation);
    }

    private static async Task<HttpResponseMessage> PostSignInAsync(HttpClient http, string user)
    {
        var form = await http.GetStringAsync("/account/sign-in", Cancellation);
        var token = AntiforgeryToken().Match(form).Groups[1].Value;
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["user"] = user,
        });
        return await http.PostAsync("/account/development-sign-in", content, Cancellation);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}
