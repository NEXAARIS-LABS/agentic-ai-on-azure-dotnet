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

    private const string GoldenToolSet = "golden-set-tools.json";

    private const string HeldOutSet = "held-out-set-tools.json";

    private const string TuningSet = "tuning-set-tools.json";

    private static string Results => Path.Combine(ProjectFolder(), "results");

    private static string PagePath => Path.Combine(ProjectFolder(), "../../docs/evaluation.md");

    [Fact]
    public async Task Answer_the_golden_sets()
    {
        var release = Environment.GetEnvironmentVariable("RUN_EVALUATION") ?? "";
        Assert.SkipUnless(
            release.Length > 0,
            "Set RUN_EVALUATION to a release name to run the evaluation. It needs Docker and takes several minutes.");

        await using var app = await StartAsync();
        var tools = new List<ToolResult>();
        foreach (var question in ToolQuestion.Load(ProjectFolder(), GoldenToolSet))
        {
            tools.Add(new ToolResult(question, await AskAsync(app, question.Question)));
        }

        var heldOut = new List<ToolResult>();
        foreach (var question in ToolQuestion.Load(ProjectFolder(), HeldOutSet))
        {
            heldOut.Add(new ToolResult(question, await AskAsync(app, question.Question)));
        }

        var documents = new List<Result>();
        foreach (var question in GoldenQuestion.Load(ProjectFolder()))
        {
            documents.Add(new Result(question, await AskAsync(app, question.Question)));
        }

        var name = $"{release} {app.Settings.Profile}";
        var settings = DescribeSettings(app.Settings);
        var memory = app.Memory.Describe();
        EvaluationReport.Save(Path.Combine(Results, "tools"), name, EvaluationReport.Measure(tools, memory), settings, EvaluationReport.DescribeMistakes(tools));
        EvaluationReport.Save(Path.Combine(Results, "held-out"), name, EvaluationReport.Measure(heldOut, memory), settings, EvaluationReport.DescribeMistakes(heldOut));
        EvaluationReport.Save(Path.Combine(Results, "documents"), name, EvaluationReport.Measure(documents, memory), settings, EvaluationReport.DescribeMistakes(documents));
        await WritePageAsync();
        Assert.All(tools.Concat(heldOut), result => Assert.NotEmpty(result.Answer.Reply));
    }

    /// <summary>Compares models on questions that are kept apart from the golden sets, so that choosing one doesn't fit it to them.</summary>
    [Fact]
    public async Task Answer_the_tuning_set()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("RUN_TUNING") is not null,
            "Set RUN_TUNING to compare models on the tuning set. It needs Docker.");

        await using var app = await StartAsync();
        var results = new List<ToolResult>();
        foreach (var question in ToolQuestion.Load(ProjectFolder(), TuningSet))
        {
            results.Add(new ToolResult(question, await AskAsync(app, question.Question)));
        }

        var settings = DescribeSettings(app.Settings);
        EvaluationReport.Save(
            Path.Combine(Results, "tuning"),
            app.Settings.Models.Chat.Replace(':', ' '),
            EvaluationReport.Measure(results, app.Memory.Describe()),
            settings,
            EvaluationReport.DescribeMistakes(results));
        await WritePageAsync();
    }

    /// <summary>
    /// Checks that the page shows the saved runs, so that it is never edited by hand. Set WRITE_EVALUATION_PAGE to
    /// write it again from the saved runs, without asking the models anything.
    /// </summary>
    [Fact]
    public async Task The_page_shows_the_saved_runs()
    {
        if (Environment.GetEnvironmentVariable("WRITE_EVALUATION_PAGE") is not null)
        {
            await WritePageAsync();
        }

        Assert.Equal(WritePage(), (await File.ReadAllTextAsync(PagePath, Cancellation)).ReplaceLineEndings("\n"));
    }

    private static async Task<RunningApp> StartAsync()
    {
        var host = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), Cancellation);
        var app = await host.BuildAsync(Cancellation);
        await app.StartAsync(Cancellation);
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        await notifications.WaitForResourceHealthyAsync("api", Cancellation);
        await notifications.WaitForResourceHealthyAsync("mcp", Cancellation);
        var api = app.CreateHttpClient("api");
        api.Timeout = TimeSpan.FromMinutes(5);

        var settings = OllamaSettings.Read(host.Configuration);
        var ollama = new HttpClient
        {
            BaseAddress = settings.Mode is OllamaMode.Existing ? new Uri(settings.Endpoint) : app.GetEndpoint("ollama", "http"),
        };
        return new RunningApp(app, api, ollama, settings, new ModelMemory(ollama, settings.Mode is OllamaMode.Gpu));
    }

    private static string WritePage() =>
        EvaluationReport.Write(
            GoldenQuestion.Load(ProjectFolder()),
            ToolQuestion.Load(ProjectFolder(), GoldenToolSet),
            ToolQuestion.Load(ProjectFolder(), HeldOutSet),
            ToolQuestion.Load(ProjectFolder(), TuningSet),
            Results);

    private static async Task WritePageAsync() => await File.WriteAllTextAsync(PagePath, WritePage(), Cancellation);

    private static async Task<Answer> AskAsync(RunningApp app, string question)
    {
        var answer = await AskAsync(app.Api, question);
        await app.Memory.SampleAsync(Cancellation);
        return answer;
    }

    private static async Task<Answer> AskAsync(HttpClient api, string question)
    {
        var clock = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/chat")
        {
            Content = JsonContent.Create(new { messages = new[] { new { speaker = "user", text = question } } }),
        };

        // Reads the reply as it arrives, so that the times are the ones a user would see.
        using var response = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Cancellation);
        response.EnsureSuccessStatusCode();

        var tools = new List<ToolCall>();
        IReadOnlyList<Statement> statements = [];
        var answered = TimeSpan.Zero;
        var reply = "";
        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(Cancellation))
        {
            switch (item.EventType)
            {
                case "tool":
                    tools.Add(JsonSerializer.Deserialize<ToolCall>(item.Data, JsonSerializerOptions.Web)!);
                    break;
                case "notice":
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

        return new Answer(reply, tools, statements, answered, clock.Elapsed);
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
            ["Tool rounds"] = $"At most {settings["Model:MaxToolRounds"]}",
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

    private sealed record RunningApp(
        DistributedApplication App, HttpClient Api, HttpClient Ollama, OllamaSettings Settings, ModelMemory Memory) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Api.Dispose();
            Ollama.Dispose();
            await App.DisposeAsync();
        }
    }
}
