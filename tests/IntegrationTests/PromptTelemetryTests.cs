using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AgenticAi.IntegrationTests;

public class PromptTelemetryTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Model = "telemetry-test";
    private const string Question = "my-private-question";
    private const string Reply = "my-private-reply";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_call_records_its_prompt_but_not_the_conversation()
    {
        // Stands in for Ollama, so this test also runs in CI.
        await using var model = WebApplication.CreateSlimBuilder().Build();
        model.Urls.Add("http://127.0.0.1:0");
        model.MapPost("/api/chat", () => Results.Text(
            $$"""{"model":"test","message":{"role":"assistant","content":"{{Reply}}"},"done":true}""" + "\n"));
        await model.StartAsync(Cancellation);

        var calls = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate.Name is "AgenticAi.Models",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = calls.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        using var configured = factory.WithWebHostBuilder(host => host
            .UseSetting("ModelProvider:Endpoint", model.Urls.Single())
            .UseSetting("Model:Name", Model));
        using var client = configured.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/chat", new { messages = new[] { new { speaker = "user", text = Question } } }, Cancellation);
        Assert.Contains(Reply, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);

        var call = Assert.Single(calls, activity => Model.Equals(activity.GetTagItem("gen_ai.request.model")));
        Assert.Equal("chat", call.GetTagItem("gen_ai.prompt.name"));
        Assert.NotNull(call.GetTagItem("gen_ai.prompt.version"));

        var recorded = string.Join('\n', call.TagObjects.Concat(call.Events.SelectMany(item => item.Tags)));
        Assert.DoesNotContain(Question, recorded, StringComparison.Ordinal);
        Assert.DoesNotContain(Reply, recorded, StringComparison.Ordinal);
    }
}
