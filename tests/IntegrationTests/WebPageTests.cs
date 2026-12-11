extern alias WebApp;

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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
        Assert.Contains("aria-label=\"Account menu for Development user: documents only, DO\"", page, StringComparison.Ordinal);
        Assert.Contains(">DO</button>", page, StringComparison.Ordinal);
        Assert.Contains("<p class=\"account-detail\">May search the documents only.</p>", page, StringComparison.Ordinal);
        Assert.Contains("<span class=\"visually-hidden\">Role: </span>Documents only", page, StringComparison.Ordinal);
        Assert.Contains("Development sign-in, not for production.", page, StringComparison.Ordinal);
        Assert.Contains("<title>Agentic AI on Azure</title>", page, StringComparison.Ordinal);

        // ARIA needs "true" or "false" in lower case. Blazor writes a C# bool as "True" or "False".
        Assert.Contains("aria-busy=\"false\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-busy=\"False\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Offers_document_questions_and_says_what_a_documents_only_role_cant_do()
    {
        using var http = factory.CreateClient();

        var page = await SignInAsync(http, "development-documents-only");

        Assert.Contains("Your role lets the assistant search the documents only.", page, StringComparison.Ordinal);
        Assert.Contains("How much does it cost to hire a Kestrel for a week?", page, StringComparison.Ordinal);
        Assert.Contains("What time does Castle Gate close in winter?", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Which bikes has Maya Patel hired?", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Offers_data_and_document_questions_to_a_role_that_may_use_the_data()
    {
        using var http = factory.CreateClient();

        var page = await SignInAsync(http, "development-documents-and-data");

        Assert.Contains("<span class=\"visually-hidden\">Role: </span>Documents and data", page, StringComparison.Ordinal);
        Assert.Contains("Which bikes has Maya Patel hired?", page, StringComparison.Ordinal);
        Assert.Contains("When did Priya Shah become a customer?", page, StringComparison.Ordinal);
        Assert.Contains("How much does it cost to hire a Kestrel for a week?", page, StringComparison.Ordinal);
        Assert.DoesNotContain("search the documents only", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_under_the_question_box_that_answers_are_written_by_ai()
    {
        using var http = factory.CreateClient();

        var page = await SignInAsync(http, "development-documents-and-data");

        Assert.Contains("<p class=\"hint\" id=\"composer-hint\">Answers are written by AI and can be wrong. Check the sources.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_when_the_account_has_no_chat_role_and_turns_off_the_composer()
    {
        await using var noRole = factory.WithWebHostBuilder(host => host.ConfigureTestServices(services =>
            services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => new AccountHandler("{\"role\":null}")))));
        using var http = noRole.CreateClient();

        var page = await SignInAsync(http, "development-documents-only");

        Assert.Contains("Your account has no chat role, so the assistant can't answer for you.", page, StringComparison.Ordinal);
        Assert.Contains("<span class=\"visually-hidden\">Role: </span>No chat role", page, StringComparison.Ordinal);
        Assert.Matches("<textarea[^>]*disabled", page);
        Assert.DoesNotContain("class=\"examples\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lets_the_person_ask_when_the_role_is_unknown()
    {
        await using var unknown = factory.WithWebHostBuilder(host => host.ConfigureTestServices(services =>
            services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => new AccountHandler(null)))));
        using var http = unknown.CreateClient();

        var page = await SignInAsync(http, "development-documents-only");

        Assert.Contains("<span class=\"visually-hidden\">Role: </span>Role unknown", page, StringComparison.Ordinal);
        Assert.DoesNotMatch("<textarea[^>]*disabled", page);
        Assert.Contains("class=\"examples\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Links_to_the_source_and_says_it_is_a_sample_on_every_page()
    {
        using var http = factory.CreateClient();

        var signIn = await http.GetStringAsync("/account/sign-in", Cancellation);
        var chat = await SignInAsync(http, "development-documents-only");

        foreach (var page in new[] { signIn, chat })
        {
            Assert.Contains("<a href=\"https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet\">Source on GitHub</a>", page, StringComparison.Ordinal);
            Assert.Contains("Reference sample, not for production", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Takes_the_name_and_footer_link_from_the_settings()
    {
        await using var branded = factory.WithWebHostBuilder(host => host
            .UseSetting("Branding:Name", "Example Help Desk")
            .UseSetting("Branding:FooterText", "")
            .UseSetting("Branding:FooterUrl", ""));
        using var http = branded.CreateClient();

        var page = await http.GetStringAsync("/account/sign-in", Cancellation);

        Assert.Contains("<title>Sign in: Example Help Desk</title>", page, StringComparison.Ordinal);
        Assert.Contains(">Example Help Desk</a>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Source on GitHub", page, StringComparison.Ordinal);
        Assert.Contains("Reference sample, not for production", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Branding:FooterUrl", "http://example.com/")]
    [InlineData("Branding:FooterUrl", "javascript:alert(1)")]
    [InlineData("Branding:FooterText", "")]
    [InlineData("Branding:Name", "")]
    [InlineData("Branding:Name", "A name that is far too long to fit in the header of the page at all")]
    public void Refuses_to_start_with_branding_it_cant_show_safely(string setting, string value)
    {
        using var broken = factory.WithWebHostBuilder(host => host.UseSetting(setting, value));

        var exception = Assert.Throws<OptionsValidationException>(() => broken.CreateClient());

        Assert.Contains("Branding", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sends_a_content_security_policy_that_allows_only_the_apps_own_files()
    {
        using var http = factory.CreateClient();

        using var response = await http.GetAsync("/account/sign-in", Cancellation);

        Assert.Equal(
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
            Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        var page = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.DoesNotMatch("<script>|<style|style=\"|https?://(?!github\\.com/NEXAARIS-LABS)", Head(page));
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

    // Everything except the footer, which links to the source.
    private static string Head(string page) => page[..page.IndexOf("<footer", StringComparison.Ordinal)];

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}

/// <summary>Answers the web app's question about the user's role, or fails it, in place of the API.</summary>
internal sealed class AccountHandler(string? body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        body is null
            ? throw new HttpRequestException("The API can't be reached.")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
}
