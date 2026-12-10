extern alias WebApp;

using System.Net;
using AgenticAi.Application.Memory;
using AgenticAi.Infrastructure.Memory;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// Runs the real chat page in Chromium: the web app on a real port, the API in memory, and the fake model in place of
/// Ollama. Checks the page with axe on its main states, at desktop and phone widths, in light and dark. Every name and
/// answer here is made up. Chromium comes from Playwright's installer; without it these tests skip locally, and fail
/// where BROWSER_TESTS is "required", as it is in CI.
/// </summary>
public sealed class BrowserTests
{
    private const string Question = "How many days of annual leave do I get?";
    private const string Answer = "You get **25 days** of annual leave a year, plus bank holidays.";
    private const string Quote = "You get 25 days of annual leave a year, plus bank holidays";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Answers_a_question_and_shows_the_quote_from_its_source()
    {
        await using var site = await Site.StartAsync();
        var page = await site.OpenAsync(new() { Width = 1280, Height = 900 });

        await page.GotoAsync("/");
        await ExpectNoAxeViolationsAsync(page, "sign-in page");
        await Site.ScreenshotAsync(page, "sign-in");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in as Development user: documents and data" }).ClickAsync();
        await WaitUntilInteractiveAsync(page);
        await ExpectNoAxeViolationsAsync(page, "empty chat");
        await Site.ScreenshotAsync(page, "chat-empty");

        // An example fills the composer and doesn't send.
        var example = page.GetByRole(AriaRole.Button, new() { Name = "How many support tickets are open?" });
        await example.ClickAsync();
        var composer = page.GetByRole(AriaRole.Textbox, new() { Name = "Your message" });
        await Assertions.Expect(composer).ToHaveValueAsync("How many support tickets are open?");
        Assert.Equal(0, await page.Locator(".message.user").CountAsync());

        await composer.FillAsync(Question);
        await composer.PressAsync("Enter");
        var citation = page.GetByRole(AriaRole.Button, new() { Name = "Source 1: document-1.md" });
        await Assertions.Expect(citation).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".message.user")).ToHaveTextAsync($"You{Question}");
        await Assertions.Expect(page.Locator(".answer strong")).ToHaveTextAsync("25 days");
        await Assertions.Expect(page.Locator(".message.assistant h2")).ToHaveTextAsync("Assistant");
        await ExpectNoAxeViolationsAsync(page, "finished answer");

        await citation.ClickAsync();
        var panel = page.Locator(".source-panel");
        await Assertions.Expect(panel.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Source 1: document-1.md");
        await Assertions.Expect(panel.Locator("mark")).ToHaveTextAsync(Quote);
        await Assertions.Expect(citation).ToHaveAttributeAsync("aria-expanded", "true");
        await ExpectNoAxeViolationsAsync(page, "source open");
        await Site.ScreenshotAsync(page, "chat-answer");

        // Escape closes the source and puts the focus back on its button.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close source 1" }).FocusAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        await Assertions.Expect(citation).ToBeFocusedAsync();

        // Copying takes the answer as written, without the page's labels or source numbers.
        await page.GetByRole(AriaRole.Button, new() { Name = "Copy answer" }).ClickAsync();
        await Assertions.Expect(page.Locator(".copied")).ToHaveTextAsync("Copied");
        Assert.Equal(Answer, await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"));

        await ExpectNoPolicyViolationsOrErrorsAsync(page, site);
    }

    [Fact]
    public async Task Fits_each_state_on_a_phone_screen_in_dark_mode()
    {
        // One question a minute, so that the second shows the rate limit's message.
        await using var site = await Site.StartAsync(questionsPerMinute: 1);
        var page = await site.OpenAsync(new() { Width = 390, Height = 844 }, ColorScheme.Dark);

        await page.GotoAsync("/");
        await ExpectFitsAsync(page, "sign-in page");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in as Development user: documents only" }).ClickAsync();
        await WaitUntilInteractiveAsync(page);
        await Assertions.Expect(page.GetByText("Your role lets the assistant search the documents only.")).ToBeVisibleAsync();
        await ExpectFitsAsync(page, "empty chat, documents only");
        await Site.ScreenshotAsync(page, "chat-phone-empty");

        var composer = page.GetByRole(AriaRole.Textbox, new() { Name = "Your message" });
        await composer.FillAsync(Question);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        var citation = page.GetByRole(AriaRole.Button, new() { Name = "Source 1: document-1.md" });
        await citation.ClickAsync();
        await page.GetByText("Tools used (1)").ClickAsync();
        await Assertions.Expect(page.Locator(".source-panel mark")).ToHaveTextAsync(Quote);
        await ExpectFitsAsync(page, "answer with its source and tools open");
        await Site.ScreenshotAsync(page, "chat-phone-answer");

        // Over the limit: the API's message, and the question back in the composer to send again. The same question
        // again, so that the earlier one, which is equal to it, must stay where it is, above its answer.
        await composer.FillAsync(Question);
        await composer.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".callout[role=alert]")).ToBeVisibleAsync();
        await Assertions.Expect(composer).ToHaveValueAsync(Question);
        await Assertions.Expect(page.Locator(".message.user")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#conversation > :first-child")).ToHaveClassAsync("message user");
        await ExpectFitsAsync(page, "error");

        // An account with no chat role: told why, and the composer is off.
        site.HasNoRole = true;
        await page.ReloadAsync();
        await WaitUntilInteractiveAsync(page);
        await Assertions.Expect(page.GetByText("Your account has no chat role")).ToBeVisibleAsync();
        await Assertions.Expect(composer).ToBeDisabledAsync();
        await ExpectFitsAsync(page, "no chat role");

        await ExpectNoPolicyViolationsOrErrorsAsync(page, site);
    }

    [Fact]
    public async Task Keeps_working_when_signing_in_again_is_needed_or_a_reply_fails()
    {
        await using var site = await Site.StartAsync();
        var page = await site.OpenAsync(new() { Width = 1280, Height = 900 });

        await page.GotoAsync("/");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in as Development user: documents and data" }).ClickAsync();
        await WaitUntilInteractiveAsync(page);
        var composer = page.GetByRole(AriaRole.Textbox, new() { Name = "Your message" });
        var alert = page.Locator(".callout[role=alert]");
        var pageStopped = page.Locator("#blazor-error-ui");

        // Entra ID has to see the user again, as when the web app restarted while the browser stayed open.
        site.TokenFailure = WebEntraSessionTests.NeedsTheUser;
        await composer.FillAsync(Question);
        await composer.PressAsync("Enter");
        await Assertions.Expect(alert).ToContainTextAsync("Your sign-in has expired, so the reply couldn't be completed.");
        await Assertions.Expect(alert.GetByRole(AriaRole.Link, new() { Name = "Sign in again" })).ToHaveAttributeAsync("href", "/account/sign-in");
        await Assertions.Expect(composer).ToHaveValueAsync(Question);
        await Assertions.Expect(page.Locator(".message.user")).ToHaveCountAsync(0);
        await Assertions.Expect(pageStopped).ToBeHiddenAsync();
        await ExpectNoAxeViolationsAsync(page, "sign-in expired");
        await Site.ScreenshotAsync(page, "chat-sign-in-expired");

        // Signing in again loads the page afresh, and the question is still in the composer.
        site.TokenFailure = null;
        await alert.GetByRole(AriaRole.Link, new() { Name = "Sign in again" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in as Development user: documents and data" }).ClickAsync();
        await WaitUntilInteractiveAsync(page);
        await Assertions.Expect(composer).ToHaveValueAsync(Question);
        await Assertions.Expect(alert).ToHaveCountAsync(0);

        // A failure that nothing expects ends that reply only.
        site.TokenFailure = () => new InvalidOperationException("A made-up failure.");
        await composer.PressAsync("Enter");
        await Assertions.Expect(alert).ToHaveTextAsync("The reply could not be completed. Please try again, or start a new chat.");
        await Assertions.Expect(composer).ToHaveValueAsync(Question);
        await Assertions.Expect(pageStopped).ToBeHiddenAsync();

        // The same page then answers.
        site.TokenFailure = null;
        await composer.PressAsync("Enter");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Source 1: document-1.md" })).ToBeVisibleAsync();
        await Assertions.Expect(alert).ToHaveCountAsync(0);
        await Assertions.Expect(pageStopped).ToBeHiddenAsync();

        await ExpectNoPolicyViolationsOrErrorsAsync(page, site);
    }

    [Fact]
    public async Task Shows_the_role_and_an_account_badge_whose_menu_works_from_the_keyboard()
    {
        await using var site = await Site.StartAsync();
        foreach (var (viewport, colours) in new[] { (new ViewportSize { Width = 1280, Height = 900 }, ColorScheme.Light), (new ViewportSize { Width = 390, Height = 844 }, ColorScheme.Dark) })
        {
            var page = await site.OpenAsync(viewport, colours);
            await page.GotoAsync("/");
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in as Development user: documents and data" }).ClickAsync();
            await WaitUntilInteractiveAsync(page);
            var width = $"{viewport.Width}px";

            // The role and the badge are both on the screen, and the menu is closed.
            var badge = page.GetByRole(AriaRole.Button, new() { Name = "Account menu for Development user: documents and data, DD" });
            var role = page.Locator(".site-header .role");
            var menu = page.Locator("#account-menu");
            await Assertions.Expect(badge).ToHaveTextAsync("DD");
            await Assertions.Expect(role).ToHaveTextAsync("Role: Documents and data");
            await Assertions.Expect(menu).ToBeHiddenAsync();
            await ExpectOnScreenAsync(page, badge, $"badge at {width}");
            await ExpectOnScreenAsync(page, role, $"role at {width}");
            await ExpectFitsAsync(page, $"header at {width}");
            await Site.ScreenshotAsync(page, $"header-{viewport.Width}");

            // Enter opens the menu and moves the focus into it. Escape closes it and puts the focus back on the badge.
            await badge.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(menu).ToBeVisibleAsync();
            var signOut = menu.GetByRole(AriaRole.Button, new() { Name = "Sign out" });
            await Assertions.Expect(signOut).ToBeFocusedAsync();
            await Assertions.Expect(menu).ToContainTextAsync("Development user: documents and data");
            await Assertions.Expect(menu).ToContainTextAsync("May search the documents and use the customer, hire and ticket data.");
            await Assertions.Expect(menu).ToContainTextAsync("Role: Documents and data");
            await ExpectOnScreenAsync(page, menu, $"menu at {width}");
            await ExpectNoAxeViolationsAsync(page, $"account menu at {width}");
            await Site.ScreenshotAsync(page, $"header-menu-{viewport.Width}");
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(menu).ToBeHiddenAsync();
            await Assertions.Expect(badge).ToBeFocusedAsync();

            // Space opens it too, and a click elsewhere closes it.
            await page.Keyboard.PressAsync(" ");
            await Assertions.Expect(menu).ToBeVisibleAsync();
            await page.Locator("main").ClickAsync(new() { Position = new() { X = 5, Y = 5 } });
            await Assertions.Expect(menu).ToBeHiddenAsync();

            await ExpectNoPolicyViolationsOrErrorsAsync(page, site);
            await page.Context.CloseAsync();
        }
    }

    private static async Task ExpectOnScreenAsync(IPage page, ILocator element, string what)
    {
        var box = await element.BoundingBoxAsync();
        var screen = page.ViewportSize!;
        Assert.True(box is not null, $"The {what} isn't shown.");
        Assert.True(
            box.X >= 0 && box.Y >= 0 && box.X + box.Width <= screen.Width && box.Y + box.Height <= screen.Height,
            $"The {what} is partly off the screen: {box.X:0},{box.Y:0} {box.Width:0}x{box.Height:0} on {screen.Width}x{screen.Height}.");
    }

    // The page answers questions only once the browser has connected to it.
    private static Task WaitUntilInteractiveAsync(IPage page) =>
        Assertions.Expect(page.Locator("main[data-interactive=true]")).ToHaveCountAsync(1);

    private static async Task ExpectFitsAsync(IPage page, string state)
    {
        var overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - window.innerWidth");
        Assert.True(overflow <= 0, $"The {state} is {overflow}px wider than the screen.");
        await ExpectNoAxeViolationsAsync(page, state);
    }

    private static async Task ExpectNoAxeViolationsAsync(IPage page, string state)
    {
        var result = await page.RunAxe();
        Assert.True(result.Violations.Length == 0, $"Accessibility problems on the {state}:\n{Describe(result.Violations)}");
    }

    private static string Describe(IEnumerable<AxeResultItem> violations) => string.Join("\n", violations.Select(violation =>
        $"{violation.Id} ({violation.Impact}): {violation.Help} at {string.Join(", ", violation.Nodes.Select(node => node.Target?.ToString()))}"));

    private static async Task ExpectNoPolicyViolationsOrErrorsAsync(IPage page, Site site)
    {
        var violations = await page.EvaluateAsync<string[]>("() => window.policyViolations ?? []");
        Assert.Empty(violations);
        Assert.Empty(site.Errors);
    }

    /// <summary>The fake model, the API, the web app on a real port, and Chromium.</summary>
    private sealed class Site : IAsyncDisposable
    {
        private const string RecordPolicyViolations =
            "window.policyViolations = []; document.addEventListener('securitypolicyviolation', e => window.policyViolations.push(`${e.violatedDirective} ${e.blockedURI}`));";

        private FakeModel _model = null!;
        private WebApplicationFactory<Program> _api = null!;
        private BrowserWebFactory _web = null!;
        private IPlaywright _playwright = null!;
        private IBrowser _browser = null!;
        private string _address = "";

        /// <summary>Console errors and script errors from the page.</summary>
        public List<string> Errors { get; } = [];

        /// <summary>True to answer the web app's question about the user's role with "none".</summary>
        public bool HasNoRole { get; set; }

        /// <summary>When set, getting a token for the API fails with the exception this makes.</summary>
        public Func<Exception>? TokenFailure { get; set; }

        public static async Task<Site> StartAsync(int questionsPerMinute = 1000)
        {
            var site = new Site();
            site._playwright = await Playwright.CreateAsync();
            try
            {
                site._browser = await site._playwright.Chromium.LaunchAsync(new() { Headless = true });
            }
            catch (PlaywrightException exception) when (exception.Message.Contains("Executable doesn't exist", StringComparison.Ordinal)
                && Environment.GetEnvironmentVariable("BROWSER_TESTS") != "required")
            {
                site._playwright.Dispose();
                Assert.Skip("Chromium isn't installed. Run tests/IntegrationTests/bin/Debug/net10.0/playwright.ps1 install chromium.");
            }

            site._model = await FakeModel.StartAsync(Answer, $$"""{"quotes":["{{Quote}}"]}""", ToolRequest.Search("annual leave"));
            site._api = new ApiFactory().WithWebHostBuilder(host => host
                .UseSetting("ModelProvider:Endpoint", site._model.Endpoint)
                .UseSetting("Limits:QuestionsPerMinute", $"{questionsPerMinute}")
                // The counter has its own fixed clock, so that two questions can't fall in two different minutes.
                .ConfigureTestServices(services => services.AddSingleton<IRequestCounter>(new InMemoryRequestCounter(new FixedClock()))));
            site._web = new BrowserWebFactory(site, () => new RoleSwitch(site, site._api.Server.CreateHandler()));
            site._web.UseKestrel(0);
            site._web.StartServer();
            site._address = site._web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return site;
        }

        public async Task<IPage> OpenAsync(ViewportSize viewport, ColorScheme colorScheme = ColorScheme.Light)
        {
            var context = await _browser.NewContextAsync(new() { BaseURL = _address, ViewportSize = viewport, ColorScheme = colorScheme });
            await context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"], new() { Origin = _address });
            var page = await context.NewPageAsync();
            await page.AddInitScriptAsync(RecordPolicyViolations);
            page.Console += (_, message) =>
            {
                if (message.Type == "error")
                {
                    Errors.Add(message.Text);
                }
            };
            page.PageError += (_, error) => Errors.Add(error);
            return page;
        }

        /// <summary>Saves a screenshot to the folder in CHAT_SCREENSHOTS, when it is set, for the documentation.</summary>
        public static async Task ScreenshotAsync(IPage page, string name)
        {
            if (Environment.GetEnvironmentVariable("CHAT_SCREENSHOTS") is { Length: > 0 } folder)
            {
                await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"{name}.png"), FullPage = true });
            }
        }

        public async ValueTask DisposeAsync()
        {
            await (_browser?.DisposeAsync() ?? ValueTask.CompletedTask);
            _playwright?.Dispose();
            await (_web?.DisposeAsync() ?? ValueTask.CompletedTask);
            await (_api?.DisposeAsync() ?? ValueTask.CompletedTask);
            await (_model?.DisposeAsync() ?? ValueTask.CompletedTask);
        }
    }

    /// <summary>Answers the role lookup with "none" while the site says so, and passes everything else to the API.</summary>
    private sealed class RoleSwitch(Site site, HttpMessageHandler api) : DelegatingHandler(api)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            site.HasNoRole && request.RequestUri?.AbsolutePath.EndsWith("/account", StringComparison.Ordinal) is true
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"role":null}""", System.Text.Encoding.UTF8, "application/json") })
                : base.SendAsync(request, cancellationToken);
    }

    /// <summary>Gets the development token, or fails as the site says.</summary>
    private sealed class TokenSwitch(Site site, WebApp::AgenticAi.Web.IApiTokens tokens) : WebApp::AgenticAi.Web.IApiTokens
    {
        public Task<string> GetAsync(System.Security.Claims.ClaimsPrincipal user, CancellationToken cancellationToken) =>
            site.TokenFailure is { } failure ? throw failure() : tokens.GetAsync(user, cancellationToken);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 8, 9, 30, 15, TimeSpan.Zero);
    }

    /// <summary>The web app with the development sign-in, calling the API through the handler it is given.</summary>
    private sealed class BrowserWebFactory(Site site, Func<HttpMessageHandler> handler) : WebApplicationFactory<WebApp::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseSetting("Auth:Mode", "Development")
                .UseSetting("Auth:SigningKey", ApiFactory.SigningKey)
                .UseSetting("Auth:ClientId", "web")
                .UseSetting("Auth:DownstreamClientId", "api")
                .UseSetting("services:api:http:0", "http://localhost")
                .ConfigureTestServices(services =>
                {
                    services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(handler));
                    services.AddSingleton<WebApp::AgenticAi.Web.IApiTokens>(provider => new TokenSwitch(
                        site, ActivatorUtilities.CreateInstance<WebApp::AgenticAi.Web.DevelopmentApiTokens>(provider)));
                });
    }
}
