extern alias WebApp;

using Microsoft.AspNetCore.Mvc.Testing;

namespace AgenticAi.IntegrationTests;

/// <summary>Reads the chat page as the server first sends it, before the browser connects.</summary>
public class WebPageTests(WebApplicationFactory<WebApp::Program> factory) : IClassFixture<WebApplicationFactory<WebApp::Program>>
{
    [Fact]
    public async Task Says_what_the_answers_come_from_and_marks_the_messages_as_not_busy()
    {
        using var http = factory.CreateClient();

        var page = await http.GetStringAsync("/", TestContext.Current.CancellationToken);

        Assert.Contains("Answers come only from its sample documents and its customer, hire and ticket data.", page, StringComparison.Ordinal);

        // ARIA needs "true" or "false" in lower case. Blazor writes a C# bool as "True" or "False".
        Assert.Contains("aria-busy=\"false\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-busy=\"False\"", page, StringComparison.Ordinal);
    }
}
