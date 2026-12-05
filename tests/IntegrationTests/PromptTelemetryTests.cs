using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;

namespace AgenticAi.IntegrationTests;

public class PromptTelemetryTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Model = "telemetry-test";
    private const string Question = "my-private-question";
    private const string Reply = "my-private-reply";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Model_calls_record_their_prompt_but_not_the_conversation()
    {
        // The search query is the question, to show that tool arguments stay out of the traces too.
        await using var model = await FakeModel.StartAsync(Reply, $$"""{"quotes":["{{Reply}}"]}""", ToolRequest.Search(Question));

        var calls = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate.Name is "AgenticAi.Models",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = calls.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        using var configured = factory.WithWebHostBuilder(host => host
            .UseSetting("ModelProvider:Endpoint", model.Endpoint)
            .UseSetting("Model:Name", Model));
        using var client = configured.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/chat", new { messages = new[] { new { speaker = "user", text = Question } } }, Cancellation);
        Assert.Contains(Reply, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);

        // One call asks for the search, the next answers, and the last checks the quotes.
        var recorded = calls.Where(activity => Model.Equals(activity.GetTagItem("gen_ai.request.model"))).ToList();
        Assert.Equal(["chat", "chat", "quotes"], recorded.Select(call => call.GetTagItem("gen_ai.prompt.name")));
        Assert.All(recorded, call => Assert.NotNull(call.GetTagItem("gen_ai.prompt.version")));
        Assert.Contains(calls, call => "search_documents".Equals(call.GetTagItem("gen_ai.tool.name")));

        var text = string.Join('\n', calls.SelectMany(call => call.TagObjects.Concat(call.Events.SelectMany(item => item.Tags))));
        Assert.DoesNotContain(Question, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Reply, text, StringComparison.Ordinal);
    }
}
