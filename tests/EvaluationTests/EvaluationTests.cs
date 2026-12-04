using System.Diagnostics;
using System.Globalization;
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
        var release = Environment.GetEnvironmentVariable("RUN_EVALUATION") ?? "";
        Assert.SkipUnless(
            release.Length > 0,
            "Set RUN_EVALUATION to a release name to run the evaluation. It needs Docker and takes several minutes.");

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

        var settings = OllamaSettings.Read(host.Configuration);
        var folder = Path.Combine(ProjectFolder(), "results");
        EvaluationReport.Save($"{release} {settings.Profile}", results, DescribeSettings(settings), folder);
        await File.WriteAllTextAsync(
            Path.Combine(ProjectFolder(), "../../docs/evaluation.md"),
            EvaluationReport.Write(GoldenQuestion.Load(ProjectFolder()), folder),
            Cancellation);
        Assert.All(results, result => Assert.NotEmpty(result.Reply));
    }

    private static async Task<Result> AskAsync(HttpClient api, GoldenQuestion question)
    {
        var clock = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/chat")
        {
            Content = JsonContent.Create(new { messages = new[] { new { speaker = "user", text = question.Question } } }),
        };

        // Reads the reply as it arrives, so that the times are the ones a user would see.
        using var response = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Cancellation);
        response.EnsureSuccessStatusCode();

        IReadOnlyList<Passage> passages = [];
        IReadOnlyList<Statement> statements = [];
        var answered = TimeSpan.Zero;
        var reply = "";
        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(Cancellation))
        {
            switch (item.EventType)
            {
                case "sources":
                    passages = JsonSerializer.Deserialize<Passage[]>(item.Data, JsonSerializerOptions.Web)!;
                    break;
                case "checking":
                    answered = clock.Elapsed;
                    break;
                case "citations":
                    statements = JsonSerializer.Deserialize<Statement[]>(item.Data, JsonSerializerOptions.Web)!;
                    break;
                default:
                    reply += item.Data;
                    break;
            }
        }

        return new Result(question, reply, passages, statements, answered, clock.Elapsed);
    }

    private static Dictionary<string, string> DescribeSettings(OllamaSettings ollama)
    {
        var source = Path.Combine(ProjectFolder(), "../../src");
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.GetFullPath(Path.Combine(source, "ApiService/appsettings.json")))
            .AddJsonFile(Path.GetFullPath(Path.Combine(source, "Indexer/appsettings.json")))
            .Build();

        return new()
        {
            ["Date of the run"] = DateTime.Now.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
            ["Chat model"] = ollama.Models.Chat,
            ["Embedding model"] = ollama.Models.Embedding,
            ["Runs on"] = ollama.Mode switch
            {
                OllamaMode.Gpu => Gpu(),
                OllamaMode.Existing => "An existing Ollama, hardware unknown",
                _ => $"Processor only, {Environment.ProcessorCount} logical processors",
            },
            ["Search"] = $"Meaning and keyword, best {settings["KnowledgeStore:Top"]} chunks",
            ["Chunk length"] = $"{settings["Indexing:ChunkLength"]} characters, {settings["Indexing:OverlapLength"]} overlap",
            ["Context limit"] = $"About {settings["Model:MaxContextTokens"]} tokens",
        };
    }

    private static string Gpu()
    {
        using var process = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=name,memory.total --format=csv,noheader")
        {
            RedirectStandardOutput = true,
        })!;
        return process.StandardOutput.ReadToEnd().Trim();
    }

    private static string ProjectFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
