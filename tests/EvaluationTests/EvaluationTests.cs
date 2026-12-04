using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgenticAi.AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticAi.EvaluationTests;

/// <summary>Asks the running app every golden question, and writes docs/evaluation.md.</summary>
public class EvaluationTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Answer_the_golden_set()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("RUN_EVALUATION") == "true",
            "Set RUN_EVALUATION to true to run the evaluation. It needs Docker and takes several minutes.");

        var host = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), Cancellation);
        await using var app = await host.BuildAsync(Cancellation);
        await app.StartAsync(Cancellation);
        await app.Services.GetRequiredService<ResourceNotificationService>()
            .WaitForResourceHealthyAsync("api", Cancellation);
        using var api = app.CreateHttpClient("api");
        api.Timeout = TimeSpan.FromMinutes(5);

        var results = new List<Result>();
        foreach (var question in GoldenQuestion.Load(ProjectFolder()))
        {
            results.Add(await AskAsync(api, question));
        }

        var report = EvaluationReport.Write(results, ReadSettings());
        await File.WriteAllTextAsync(Path.Combine(ProjectFolder(), "../../docs/evaluation.md"), report, Cancellation);
        Assert.All(results, result => Assert.NotEmpty(result.Reply));
    }

    private static async Task<Result> AskAsync(HttpClient api, GoldenQuestion question)
    {
        var clock = Stopwatch.StartNew();
        using var response = await api.PostAsJsonAsync(
            "/chat", new { messages = new[] { new { speaker = "user", text = question.Question } } }, Cancellation);
        response.EnsureSuccessStatusCode();

        IReadOnlyList<Passage> passages = [];
        var reply = "";
        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(Cancellation))
        {
            if (item.EventType == "sources")
            {
                passages = JsonSerializer.Deserialize<Passage[]>(item.Data, JsonSerializerOptions.Web)!;
            }
            else
            {
                reply += item.Data;
            }
        }

        return new Result(question, reply, passages, clock.Elapsed);
    }

    private static Dictionary<string, string> ReadSettings()
    {
        var source = Path.Combine(ProjectFolder(), "../../src");
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.GetFullPath(Path.Combine(source, "ApiService/appsettings.json")))
            .AddJsonFile(Path.GetFullPath(Path.Combine(source, "Indexer/appsettings.json")))
            .Build();

        return new()
        {
            ["Chat model"] = LocalModels.Chat,
            ["Embedding model"] = LocalModels.Embedding,
            ["Search"] = $"Meaning and keyword, best {settings["KnowledgeStore:Top"]} chunks",
            ["Chunk length"] = $"{settings["Indexing:ChunkLength"]} characters, {settings["Indexing:OverlapLength"]} overlap",
            ["Context limit"] = $"About {settings["Model:MaxContextTokens"]} tokens",
        };
    }

    private static string ProjectFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
