using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using AgenticAi.Application.Tools;
using AgenticAi.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// The role tests against real Entra ID tokens, from the two test clients that infra/entra/setup.ps1 creates. They
/// read the AppHost's user-secrets, so they are skipped in CI and on any computer where the script hasn't been run.
/// </summary>
public class EntraTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_documents_only_token_from_entra_gets_no_data_tools()
    {
        var entra = EntraSettings.RequireConfigured();
        await using var model = await FakeModel.StartAsync(
            "I can't see customer data.", """{"quotes":[]}""", new ToolRequest("list_tickets", new() { ["customer_name"] = "Anna Cole" }));
        using var client = ApiClient(entra, model, allowApplicationCallers: true);
        client.DefaultRequestHeaders.Authorization = Bearer(await entra.TokenAsync(entra.DocumentsOnly, entra.ApiClientId));

        var events = await ReadEventsAsync(await client.PostAsJsonAsync("/chat", new { message = "List Anna Cole's tickets." }, Cancellation));

        Assert.Equal("data-not-permitted", Assert.Single(events, item => item.EventType == "notice").Data);
        Assert.DoesNotContain(events, item => item.EventType == "tool");
    }

    [Fact]
    public async Task A_documents_and_data_token_from_entra_may_use_the_data_tools()
    {
        var entra = EntraSettings.RequireConfigured();
        await using var model = await FakeModel.StartAsync(
            "Anna Cole has 2 open tickets.", """{"quotes":[]}""", new ToolRequest("list_tickets", new() { ["customer_name"] = "Anna Cole" }));
        using var client = ApiClient(entra, model, allowApplicationCallers: true);
        client.DefaultRequestHeaders.Authorization = Bearer(await entra.TokenAsync(entra.DocumentsAndData, entra.ApiClientId));

        var events = await ReadEventsAsync(await client.PostAsJsonAsync("/chat", new { message = "List Anna Cole's tickets." }, Cancellation));

        var tool = JsonSerializer.Deserialize<JsonElement>(Assert.Single(events, item => item.EventType == "tool").Data);
        Assert.Equal("list_tickets", tool.GetProperty("name").GetString());
        Assert.Equal(2, tool.GetProperty("rowCount").GetInt32());
    }

    [Fact]
    public async Task Says_which_chat_role_entra_gave_each_test_client()
    {
        var entra = EntraSettings.RequireConfigured();
        await using var model = await FakeModel.StartAsync("Hello.", """{"quotes":[]}""");
        using var client = ApiClient(entra, model, allowApplicationCallers: true);

        var granted = new List<string?>();
        foreach (var testClient in new[] { entra.DocumentsAndData, entra.DocumentsOnly })
        {
            client.DefaultRequestHeaders.Authorization = Bearer(await entra.TokenAsync(testClient, entra.ApiClientId));
            granted.Add((await client.GetFromJsonAsync<JsonElement>("/account", Cancellation)).GetProperty("role").GetString());
        }

        Assert.Equal([Roles.DocumentsAndData, Roles.DocumentsOnly], granted);
    }

    [Fact]
    public async Task An_applications_token_from_entra_is_refused_unless_allowed()
    {
        var entra = EntraSettings.RequireConfigured();
        await using var model = await FakeModel.StartAsync("Hello.", """{"quotes":[]}""");
        using var client = ApiClient(entra, model, allowApplicationCallers: false);
        client.DefaultRequestHeaders.Authorization = Bearer(await entra.TokenAsync(entra.DocumentsAndData, entra.ApiClientId));

        using var response = await client.PostAsync("/chat/runs/0123456789abcdef0123456789abcdef/resume", null, Cancellation);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task With_entra_a_development_token_is_refused()
    {
        var entra = EntraSettings.RequireConfigured();
        await using var model = await FakeModel.StartAsync("Hello.", """{"quotes":[]}""");
        using var client = ApiClient(entra, model, allowApplicationCallers: true);
        client.DefaultRequestHeaders.Authorization = Bearer(ApiFactory.TokenFor(DevelopmentUser.DocumentsAndData));

        using var response = await client.PostAsync("/chat/runs/0123456789abcdef0123456789abcdef/resume", null, Cancellation);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private HttpClient ApiClient(EntraSettings entra, FakeModel model, bool allowApplicationCallers)
    {
        WebApplicationFactory<Program> configured = factory.WithWebHostBuilder(host => host
            .UseSetting("ModelProvider:Endpoint", model.Endpoint)
            .UseSetting("Auth:Mode", "Entra")
            .UseSetting("Auth:TenantId", entra.TenantId)
            .UseSetting("Auth:ClientId", entra.ApiClientId)
            .UseSetting("Auth:AllowApplicationCallers", $"{allowApplicationCallers}")
            .ConfigureTestServices(services => services.AddSingleton<IDataTools>(new FixedDataTools())));
        return configured.CreateClient();
    }

    private static AuthenticationHeaderValue Bearer(string token) => new("Bearer", token);

    private static async Task<List<SseItem<string>>> ReadEventsAsync(HttpResponseMessage response)
    {
        using (response)
        {
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
            return await SseParser.Create(stream).EnumerateAsync(Cancellation).ToListAsync(Cancellation);
        }
    }
}
