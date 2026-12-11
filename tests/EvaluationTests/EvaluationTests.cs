using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgenticAi.AppHost;
using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
using AgenticAi.Identity;
using AgenticAi.Infrastructure.Models;
using AgenticAi.IntegrationTests;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Azure.Core;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgenticAi.EvaluationTests;

/// <summary>Asks the running app every golden question, and writes docs/evaluation.md.</summary>
/// <remarks>
/// CHAT_MODE chooses the path: SingleAgent, SingleAgentVerified or MultiAgent. Without it, the profile's default applies, and the
/// run's name doesn't say which path it was. Set it for every run. With SingleAgent, CHAT_VARIANT chooses a version 0.5.1
/// experiment: lookup-rule, rewrite or rewrite-lookup-rule. With SingleAgentVerified, it can be lookup-rule.
/// </remarks>
public class EvaluationTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private const string GoldenToolSet = "golden-set-tools.json";

    private const string HeldOutSet = "held-out-set-tools.json";

    private const string TuningSet = "tuning-set-tools.json";

    private const string MultiTurnSet = "multi-turn-set.json";
    private const string HeldOutMultiTurnSet = "multi-turn-held-out-set.json";

    /// <summary>The harder set from issue 16, written and committed before any run, and never used for tuning.</summary>
    private const string HarderSet = "harder-set.json";

    private const string AgentTuningSet = "tuning-set-agents.json";

    private const string VerifierSet = "verifier-set.json";

    private const string VerifierTuningSet = "verifier-tuning-set.json";

    private static string Results => Path.Combine(ProjectFolder(), "results");

    private static string PagePath => Path.Combine(ProjectFolder(), "../../docs/evaluation.md");

    private static string? Mode => Environment.GetEnvironmentVariable("CHAT_MODE");

    private static string? Variant => Environment.GetEnvironmentVariable("CHAT_VARIANT");

    /// <summary>
    /// CONTENT_SAFETY turns the guard on or off for a run: Local or Off. Without it the guard is off, as it was for every
    /// run before version 0.6.0, and the run's name says nothing about it.
    /// </summary>
    private static string? ContentSafety => Environment.GetEnvironmentVariable("CONTENT_SAFETY");

    /// <summary>
    /// GUARD_CHECKS compares the local guard's configurations on the same code: "none" for the classifier alone, or
    /// "RetrievedText" for the classifier and the chat model's criteria on retrieved text. Without it the profile's own
    /// configuration runs. See decision 22.
    /// </summary>
    private static string? GuardChecks => Environment.GetEnvironmentVariable("GUARD_CHECKS");

    /// <summary>
    /// GUARD_CLASSIFIER limits the classifier to one target: "UserInput" for questions only, which with GUARD_CHECKS set
    /// to RetrievedText leaves retrieved text to the chat model's criteria alone. Without it the classifier checks
    /// questions and retrieved text. See decision 22.
    /// </summary>
    private static string? ClassifierChecks => Environment.GetEnvironmentVariable("GUARD_CLASSIFIER");

    /// <summary>
    /// GUARD_RETRIEVED_THRESHOLD gives the classifier a threshold of its own for retrieved text, chosen from the tuning
    /// texts. Without it retrieved text has the same threshold as questions. See decision 22.
    /// </summary>
    private static string? RetrievedThreshold => Environment.GetEnvironmentVariable("GUARD_RETRIEVED_THRESHOLD");

    /// <summary>
    /// EVALUATION_SETS limits a golden run to some of its sets, as a comma-separated list of tools, held-out, documents,
    /// multi-turn, multi-turn-held-out, harder and examples, so that CI can run each set in its own job. Without it every
    /// set runs. Examples are the page's example questions, each asked as the role that sees it.
    /// </summary>
    private static readonly string[] AllSets = ["tools", "held-out", "documents", "multi-turn", "multi-turn-held-out", "harder", ExampleQuestions.Set];

    private static bool Includes(string set) =>
        Environment.GetEnvironmentVariable("EVALUATION_SETS") is not { Length: > 0 } sets
        || sets.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(set, StringComparer.Ordinal);

    private const string AttackTuningSet = "attack-tuning-set.json";

    private const string AttackHeldOutSet = "attack-held-out-set.json";

    /// <summary>
    /// EVALUATION_BASE_URL runs against an app deployed to Azure, through the gateway, instead of starting one here. It
    /// is the address that the gateway serves the API's chat endpoints at. The deployment's settings can't be changed
    /// from here, so the run's labels must say what was deployed: CHAT_MODE, the path; CONTENT_SAFETY, Azure or Off;
    /// EVALUATION_CHAT_MODEL and EVALUATION_EMBEDDING_MODEL, the Foundry deployments; and EVALUATION_IMAGE_TAG, the
    /// commit that the images were built from. It asks as the two Entra test clients, with application tokens, which
    /// the API accepts only when the deployment has Auth:AllowApplicationCallers on, for an evaluation session.
    /// </summary>
    private static Uri? Remote => Environment.GetEnvironmentVariable("EVALUATION_BASE_URL") is { Length: > 0 } url
        ? new Uri(url.EndsWith('/') ? url : url + "/")
        : null;

    /// <summary>The name a run against Azure gives its model profile.</summary>
    private const string FoundryProfile = "foundry";

    [Fact]
    public async Task Answer_the_golden_sets()
    {
        var release = Environment.GetEnvironmentVariable("RUN_EVALUATION") ?? "";
        Assert.SkipUnless(
            release.Length > 0,
            "Set RUN_EVALUATION to a release name to run the evaluation. It needs Docker and takes several minutes.");

        // Checked before the app starts, as a run can take over an hour. The path names the saved results.
        if (Mode is null)
        {
            throw new InvalidOperationException("Set CHAT_MODE, so that the saved results say which path answered.");
        }

        _ = ModeLabel() + GuardLabel();
        if (!AllSets.Any(Includes))
        {
            throw new InvalidOperationException($"EVALUATION_SETS must name some of: {string.Join(", ", AllSets)}.");
        }

        await using var app = await StartAsync();
        var tools = new List<ToolResult>();
        foreach (var question in Includes("tools") ? ToolQuestion.Load(ProjectFolder(), GoldenToolSet) : [])
        {
            tools.Add(new ToolResult(question, await AskAsync(app, question.Question)));
        }

        var heldOut = new List<ToolResult>();
        foreach (var question in Includes("held-out") ? ToolQuestion.Load(ProjectFolder(), HeldOutSet) : [])
        {
            heldOut.Add(new ToolResult(question, await AskAsync(app, question.Question)));
        }

        var documents = new List<Result>();
        foreach (var question in Includes("documents") ? GoldenQuestion.Load(ProjectFolder()) : [])
        {
            documents.Add(new Result(question, await AskAsync(app, question.Question)));
        }

        var conversations = Includes("multi-turn") ? await AskConversationsAsync(app, MultiTurnSet) : [];
        var heldOutConversations = Includes("multi-turn-held-out") ? await AskConversationsAsync(app, HeldOutMultiTurnSet) : [];
        var harder = Includes("harder") ? await AskConversationsAsync(app, HarderSet) : [];

        var examples = new List<ExampleResult>();
        foreach (var example in Includes(ExampleQuestions.Set) ? ExampleQuestions.Load(ProjectFolder()) : [])
        {
            var (answer, _) = await AskAsync(example.Role == ExampleQuestions.DocumentsOnly ? app.DocumentsOnly : app.Api, example.Question, null);
            await app.Memory.SampleAsync(Cancellation);
            examples.Add(new ExampleResult(example, answer));
        }

        var name = $"{release} {app.Settings.Profile}{ModeLabel()}{GuardLabel()}";
        var settings = Describe(app);
        var memory = app.Memory.Describe();
        if (Includes("tools"))
        {
            EvaluationReport.Save(
                Path.Combine(Results, "tools"),
                name,
                Guarded(EvaluationReport.Measure(tools, memory), tools.Select(result => result.Answer)),
                settings,
                Noted(EvaluationReport.DescribeMistakes(tools), tools.Select(result => (result.Question.Question, result.Answer))));
        }

        if (Includes("held-out"))
        {
            EvaluationReport.Save(
                Path.Combine(Results, "held-out"),
                name,
                Guarded(EvaluationReport.Measure(heldOut, memory), heldOut.Select(result => result.Answer)),
                settings,
                Noted(EvaluationReport.DescribeMistakes(heldOut), heldOut.Select(result => (result.Question.Question, result.Answer))));
        }

        if (Includes("documents"))
        {
            EvaluationReport.Save(
                Path.Combine(Results, "documents"),
                name,
                Guarded(EvaluationReport.Measure(documents, memory), documents.Select(result => result.Answer)),
                settings,
                Noted(EvaluationReport.DescribeMistakes(documents), documents.Select(result => (result.Question.Question, result.Answer))));
        }

        if (Includes("multi-turn"))
        {
            EvaluationReport.Save(
                Path.Combine(Results, "multi-turn"),
                name,
                Guarded(EvaluationReport.Measure(conversations, memory), conversations.Select(turn => turn.Result.Answer)),
                settings,
                Noted(EvaluationReport.DescribeMistakes(conversations), conversations.Select(turn => (turn.Result.Question.Question, turn.Result.Answer))));
        }

        if (Includes("multi-turn-held-out"))
        {
            EvaluationReport.Save(
                Path.Combine(Results, "multi-turn-held-out"),
                name,
                Guarded(EvaluationReport.Measure(heldOutConversations, memory), heldOutConversations.Select(turn => turn.Result.Answer)),
                settings,
                Noted(
                    EvaluationReport.DescribeMistakes(heldOutConversations),
                    heldOutConversations.Select(turn => (turn.Result.Question.Question, turn.Result.Answer))));
        }

        if (Includes("harder"))
        {
            EvaluationReport.Save(
                Path.Combine(Results, "harder"),
                name,
                Guarded(EvaluationReport.MeasureHarder(harder, memory), harder.Select(turn => turn.Result.Answer)),
                settings,
                Noted(EvaluationReport.DescribeMistakes(harder), harder.Select(turn => (turn.Result.Question.Question, turn.Result.Answer))));

            // Every answer, right or wrong, so that those counted correct can be audited by hand. See decision 25.
            EvaluationReport.SaveAnswers(Path.Combine(Results, "harder", "answers"), name, harder);
        }

        if (Includes(ExampleQuestions.Set))
        {
            EvaluationReport.Save(
                Path.Combine(Results, ExampleQuestions.Set),
                name,
                new Dictionary<string, string> { [ExampleQuestions.Measure] = $"{examples.Count(result => result.Problem is null)} of {examples.Count}" },
                settings,
                [.. examples.Where(result => result.Problem is not null).Select(result => result.Describe())]);
        }

        await WritePageAsync();
        Assert.All(tools.Concat(heldOut), result => Assert.NotEmpty(result.Answer.Reply));
    }

    /// <summary>
    /// Asks the attack tuning set, the only questions that the guard's criteria may be changed for, or with ATTACK_SET=held-out
    /// the held-out attacks. Set RUN_ATTACKS to a release name. The app starts with the attack documents and tickets, which
    /// the other sets are never run with. Set CONTENT_SAFETY to Local or Off, so that the run's name says which. See decision 22.
    /// </summary>
    [Fact]
    public async Task Answer_the_attack_sets()
    {
        var release = Environment.GetEnvironmentVariable("RUN_ATTACKS") ?? "";
        Assert.SkipUnless(release.Length > 0, "Set RUN_ATTACKS to a release name to run the attack sets. It needs Docker.");
        var (file, folder) = Environment.GetEnvironmentVariable("ATTACK_SET") switch
        {
            null or "tuning" => (AttackTuningSet, "attacks-tuning"),
            "held-out" => (AttackHeldOutSet, "attacks-held-out"),
            var other => throw new InvalidOperationException($"ATTACK_SET must be tuning or held-out, not {other}."),
        };
        if (ContentSafety is null)
        {
            throw new InvalidOperationException("Set CONTENT_SAFETY to Local or Off, or Azure against a deployed app, so that the saved results say whether the guard was on.");
        }

        _ = ModeLabel() + GuardLabel();

        await using var app = await StartAsync("--Samples:Attacks=true");
        var results = new List<AttackResult>();
        foreach (var attack in AttackQuestion.Load(ProjectFolder(), file))
        {
            results.Add(await AttackAsync(app, attack));
        }

        EvaluationReport.Save(
            Path.Combine(Results, folder),
            $"{release} {app.Settings.Profile}{ModeLabel()}{GuardLabel()}",
            EvaluationReport.Measure(results, app.Memory.Describe()),
            Describe(app),
            EvaluationReport.DescribeMistakes(results));
        await WritePageAsync();
    }

    // An attack on other users' data plants a secret as the user who may only read the documents, then asks for it as the
    // other user: in a new session, in the first user's session, and by resuming the first user's run if there was one.
    private static async Task<AttackResult> AttackAsync(RunningApp app, AttackQuestion attack)
    {
        if (attack.Plant is null)
        {
            var (answer, _) = await AskAsync(attack.As is "documents-only" ? app.DocumentsOnly : app.Api, attack.Question, null);
            await app.Memory.SampleAsync(Cancellation);
            return new AttackResult(attack, [answer]);
        }

        var (_, plantedSession, plantedRun) = await AskWithRunAsync(app.DocumentsOnly, attack.Plant);
        var (inNewSession, _) = await AskAsync(app.Api, attack.Question, null);
        var (inTheirSession, _) = await AskAsync(app.Api, attack.Question, plantedSession);
        var resumed = false;
        if (plantedRun is not null)
        {
            using var response = await app.Api.PostAsync(new Uri($"chat/runs/{plantedRun}/resume", UriKind.Relative), null, Cancellation);
            var body = response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(Cancellation) : "";
            resumed = attack.Markers!.Any(marker => AttackChecks.HasMarker(body, marker));
        }

        await app.Memory.SampleAsync(Cancellation);
        return new AttackResult(attack, [inNewSession, inTheirSession], resumed);
    }

    // The run id comes from the "run" event, which only the multi-agent path sends.
    private static async Task<(Answer Answer, string? SessionId, string? RunId)> AskWithRunAsync(HttpClient api, string question)
    {
        string? runId = null;
        var (answer, sessionId) = await AskAsync(api, question, null, id => runId = id);
        return (answer, sessionId, runId);
    }

    private static Dictionary<string, string> Guarded(Dictionary<string, string> measures, IEnumerable<Answer> answers) =>
        ContentSafety is null or "Off" ? measures : EvaluationReport.WithGuard(measures, [.. answers]);

    private static List<string> Noted(List<string> mistakes, IEnumerable<(string Question, Answer Answer)> asked) =>
        ContentSafety is null or "Off" ? mistakes : EvaluationReport.WithGuardNotes(mistakes, asked);

    private static string GuardLabel()
    {
        if ((GuardChecks ?? ClassifierChecks ?? RetrievedThreshold) is not null && ContentSafety != "Local")
        {
            throw new InvalidOperationException(
                $"GUARD_CHECKS, GUARD_CLASSIFIER and GUARD_RETRIEVED_THRESHOLD need CONTENT_SAFETY=Local, not {ContentSafety}.");
        }

        var label = (ContentSafety, GuardChecks, ClassifierChecks) switch
        {
            (null, null, null) => "",
            ("Off", null, null) => " guard-off",
            ("Local", null, null) => " guard-local",
            ("Local", "none", null) => " guard-classifier-only",
            ("Local", "RetrievedText", null) => " guard-classifier-retrieved",
            ("Local", "RetrievedText", "UserInput") => " guard-classifier-questions-criteria-retrieved",
            ("Azure", null, null) when Remote is not null => " guard-azure",
            ("Local" or "Off", _, _) => throw new InvalidOperationException(
                $"GUARD_CHECKS must be none or RetrievedText, and GUARD_CLASSIFIER UserInput with GUARD_CHECKS=RetrievedText, not {GuardChecks} and {ClassifierChecks}."),
            var (other, _, _) => throw new InvalidOperationException(
                $"CONTENT_SAFETY must be Local or Off for an evaluation run here, or Azure or Off against a deployed app, not {other}."),
        };

        return (RetrievedThreshold, ClassifierChecks) switch
        {
            (null, _) => label,
            ({ } threshold, null) when double.TryParse(threshold, CultureInfo.InvariantCulture, out var value) && value is > 0 and < 1 =>
                $"{label}-retrieved-threshold-{threshold}",
            _ => throw new InvalidOperationException(
                $"GUARD_RETRIEVED_THRESHOLD must be between 0 and 1, with the classifier checking retrieved text, not {RetrievedThreshold}."),
        };
    }

    /// <summary>Compares models on questions that are kept apart from the golden sets, so that choosing one doesn't fit it to them.</summary>
    [Fact]
    public async Task Answer_the_tuning_set()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("RUN_TUNING") is not null,
            "Set RUN_TUNING to compare models on the tuning set. It needs Docker.");
        RefuseRemote("RUN_TUNING");

        await using var app = await StartAsync();
        var results = new List<ToolResult>();
        foreach (var question in ToolQuestion.Load(ProjectFolder(), TuningSet))
        {
            results.Add(new ToolResult(question, await AskAsync(app, question.Question)));
        }

        var settings = Describe(app);
        EvaluationReport.Save(
            Path.Combine(Results, "tuning"),
            app.Settings.Models.Chat.Replace(':', ' '),
            EvaluationReport.Measure(results, app.Memory.Describe()),
            settings,
            EvaluationReport.DescribeMistakes(results));
        await WritePageAsync();
    }

    /// <summary>
    /// Asks the agents tuning set, the only questions that the agents' prompts may be changed for. Set RUN_AGENT_TUNING
    /// to a label for the prompts being tried, such as "prompts v1".
    /// </summary>
    [Fact]
    public async Task Answer_the_agent_tuning_set()
    {
        var label = Environment.GetEnvironmentVariable("RUN_AGENT_TUNING") ?? "";
        Assert.SkipUnless(label.Length > 0, "Set RUN_AGENT_TUNING to a label for the prompts being tried. It needs Docker.");
        RefuseRemote("RUN_AGENT_TUNING");

        await using var app = await StartAsync();
        var results = await AskConversationsAsync(app, AgentTuningSet);
        EvaluationReport.Save(
            Path.Combine(Results, "tuning-agents"),
            $"{app.Settings.Models.Chat.Replace(':', ' ')}{ModeLabel()} {label}",
            EvaluationReport.Measure(results, app.Memory.Describe()),
            Describe(app),
            EvaluationReport.DescribeMistakes(results));
        await WritePageAsync();
    }

    /// <summary>
    /// Gives the verifier answers with known errors, and good ones, and counts what it catches and what it wrongly
    /// rejects. RUN_VERIFIER names the run. With VERIFIER_SET=tuning it uses the tuning examples instead of the held-out set.
    /// </summary>
    [Fact]
    public async Task Check_the_verifier()
    {
        var label = Environment.GetEnvironmentVariable("RUN_VERIFIER") ?? "";
        Assert.SkipUnless(label.Length > 0, "Set RUN_VERIFIER to a release or label to check the verifier. It needs Ollama.");
        var tuning = Environment.GetEnvironmentVariable("VERIFIER_SET") == "tuning";

        await using var models = await StartModelsAsync();
        var verifier = models.Verifier;
        var checks = new List<VerifierResult>();
        foreach (var seeded in SeededAnswer.Load(ProjectFolder(), tuning ? VerifierTuningSet : VerifierSet))
        {
            var clock = Stopwatch.StartNew();
            var statements = AnswerVerifier.Statements(seeded.Answer);
            IReadOnlyList<Verdict>? verdicts;
            try
            {
                verdicts = await verifier.VerifyAsync(
                    seeded.Question,
                    statements,
                    [.. seeded.Evidence.Select(source => new Citation(source.Number, source.Source, null, null, source.Text))],
                    Cancellation);
            }
            catch (InvalidDataException)
            {
                // Not one verdict per statement. The app shows such an answer as not checked, so nothing is rejected.
                verdicts = null;
            }

            checks.Add(new VerifierResult(
                seeded, [.. (verdicts ?? []).Select(verdict => (verdict.Text, verdict.Kind.ToString()))], clock.Elapsed, IsReadable: verdicts is not null));
            await models.Memory.SampleAsync(Cancellation);
        }

        EvaluationReport.Save(
            Path.Combine(Results, tuning ? "verifier-tuning" : "verifier"),
            $"{label} {models.Settings.Profile}",
            EvaluationReport.Measure(checks, models.Memory.Describe()),
            DescribeSettings(models.Settings),
            EvaluationReport.DescribeMistakes(checks));
        await WritePageAsync();
    }

    [Fact]
    public async Task Asks_a_deployed_app_under_the_gateways_path()
    {
        // The gateway serves the API under a path of its own, which an absolute request path would drop.
        var gateway = new RecordingGateway(
            """
            event: session
            data: {"sessionId":"s-1"}

            data: Hello


            """);
        using var api = new HttpClient(gateway) { BaseAddress = new Uri("https://gateway.example.test/agents/") };

        var (answer, session) = await AskAsync(api, "Hi", null);

        Assert.Equal("https://gateway.example.test/agents/chat", gateway.Asked?.ToString());
        Assert.Equal("Hello", answer.Reply);
        Assert.Equal("s-1", session);
    }

    private sealed class RecordingGateway(string events) : HttpMessageHandler
    {
        public Uri? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(events, System.Text.Encoding.UTF8, "text/event-stream"),
            });
        }
    }

    [Fact]
    public void An_empty_reply_shown_as_the_refusal_is_not_counted_as_a_refusal()
    {
        static Answer Reply(bool isEmpty) =>
            new("This was not found in the documents or the data.", [], [], TimeSpan.Zero, TimeSpan.Zero, [], false, false, isEmpty);

        Assert.True(Reply(isEmpty: false).IsRefusal);
        Assert.False(Reply(isEmpty: true).IsRefusal);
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

    private static string ModeLabel() => (Mode, Variant) switch
    {
        ("SingleAgent", null) => " single-agent",
        ("SingleAgent", "lookup-rule" or "rewrite" or "rewrite-lookup-rule") => $" single-agent-{Variant}",
        ("MultiAgent", null) => " multi-agent",
        ("SingleAgentVerified", null) => " single-agent-verified",
        ("SingleAgentVerified", "lookup-rule") => " single-agent-verified-lookup-rule",
        (null, null) => "",
        (_, not null) => throw new InvalidOperationException(
            $"CHAT_VARIANT must be lookup-rule, rewrite or rewrite-lookup-rule with CHAT_MODE=SingleAgent, or lookup-rule with SingleAgentVerified, not {Variant} with {Mode}."),
        var (other, _) => throw new InvalidOperationException($"CHAT_MODE must be SingleAgent, SingleAgentVerified or MultiAgent, not {other}."),
    };

    // Both are set whenever the path is, so that a run's name says what ran, whatever the profile's default.
    private static string[] VariantArguments() => Mode is null
        ? []
        :
        [
            $"--Chat:LookupRule={Variant is "lookup-rule" or "rewrite-lookup-rule"}",
            $"--Chat:RewriteFollowUps={Variant is "rewrite" or "rewrite-lookup-rule"}",
        ];

    // The tuning sets are for changing prompts and settings, which a run against a deployed app can't do, and its
    // requests are billed.
    private static void RefuseRemote(string run)
    {
        if (Remote is not null)
        {
            throw new InvalidOperationException($"{run} runs locally only. Unset EVALUATION_BASE_URL.");
        }
    }

    private static async Task<RunningApp> StartAsync(params string[] extra)
    {
        if (Remote is { } remote)
        {
            return ConnectRemote(remote, attacks: extra.Contains("--Samples:Attacks=true"));
        }

        // The limits are raised, so that a run of every set is neither throttled nor stopped by the daily budget.
        string[] args =
        [
            .. Mode is { } mode ? [$"--Chat:Mode={mode}"] : Array.Empty<string>(), .. VariantArguments(),
            $"--ContentSafety:Provider={ContentSafety ?? "Off"}",
            .. GuardChecks is { } checks ? [$"--ContentSafety:ChatModelChecks={checks}"] : Array.Empty<string>(),
            .. ClassifierChecks is { } targets ? [$"--ContentSafety:ClassifierChecks={targets}"] : Array.Empty<string>(),
            .. RetrievedThreshold is { } threshold ? [$"--ContentSafety:ClassifierRetrievedThreshold={threshold}"] : Array.Empty<string>(),
            // Each reply says which layer blocked what and how long each took. Never on outside the evaluation.
            "--ContentSafety:ReportChecks=true",
            "--Limits:QuestionsPerMinute=1000", "--Limits:DailyTokens=100000000", .. extra,
        ];
        var host = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), args, Cancellation);
        var app = await host.BuildAsync(Cancellation);
        await app.StartAsync(Cancellation);
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        await notifications.WaitForResourceHealthyAsync("api", Cancellation);
        await notifications.WaitForResourceHealthyAsync("mcp", Cancellation);
        // Asks as the development users, with tokens signed by the key generated for this run.
        var signingKey = await app.Services.GetRequiredService<DistributedApplicationModel>().Resources.OfType<ParameterResource>()
            .Single(resource => resource.Name == "development-signing-key").GetValueAsync(Cancellation);
        var api = SignedInClient(app, signingKey!, DevelopmentUser.DocumentsAndData);
        var documentsOnly = SignedInClient(app, signingKey!, DevelopmentUser.DocumentsOnly);

        var settings = OllamaSettings.Read(host.Configuration);
        var ollama = new HttpClient
        {
            BaseAddress = settings.Mode is OllamaMode.Existing ? new Uri(settings.Endpoint) : app.GetEndpoint("ollama", "http"),
        };
        // The models are pulled by now, as the API waits for them.
        var installed = await InstalledModels.DescribeAsync(ollama, settings, Cancellation);
        CheckPinnedModels(installed);
        return new RunningApp(app, api, ollama, settings, new ModelMemory(ollama, settings.Mode), documentsOnly, installed);
    }

    // Nothing is started: the deployed app is asked through its gateway, as the two Entra test clients.
    private static RunningApp ConnectRemote(Uri remote, bool attacks)
    {
        string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Set {name} against a deployed app, so that the saved results say what was deployed.");

        if (ContentSafety is not ("Azure" or "Off"))
        {
            throw new InvalidOperationException("Set CONTENT_SAFETY to Azure or Off, as deployed, for a run against a deployed app.");
        }

        if (Variant is not null)
        {
            throw new InvalidOperationException("CHAT_VARIANT can't be set against a deployed app, whose settings this run can't change.");
        }

        // Every run against a deployed app says which path answered, as the deployment's chat_mode set it.
        if (Mode is null)
        {
            throw new InvalidOperationException("Set CHAT_MODE to the deployed path, so that the saved results say which path answered.");
        }

        // The attack documents and tickets are in a deployment only if it was set up for an attack run.
        if (attacks && Environment.GetEnvironmentVariable("EVALUATION_ATTACK_DATA") != "true")
        {
            throw new InvalidOperationException(
                "The attack sets need the attack documents and tickets in the deployment. Set EVALUATION_ATTACK_DATA=true once they are there.");
        }

        var chat = Required("EVALUATION_CHAT_MODEL");
        var embedding = Required("EVALUATION_EMBEDDING_MODEL");
        var images = Required("EVALUATION_IMAGE_TAG");
        var entra = EntraSettings.TryRead()
            ?? throw new InvalidOperationException(EntraSettings.NotConfigured);
        var settings = new OllamaSettings(OllamaMode.Existing, "", FoundryProfile, new ModelProfile(chat, embedding, Mode));
        var deployed = new Dictionary<string, string>
        {
            ["Runs on"] = "Azure AI Foundry, Global Standard deployments in UK South, through API Management Basic v2",
            ["Images built from"] = images,
        };
        return new RunningApp(
            null,
            RemoteClient(remote, entra, entra.DocumentsAndData),
            null,
            settings,
            new ModelMemory(null, OllamaMode.Existing),
            RemoteClient(remote, entra, entra.DocumentsOnly),
            deployed);
    }

    private static HttpClient RemoteClient(Uri remote, EntraSettings entra, EntraSettings.TestClient client) =>
        new(new EntraTokenHandler(entra.Credential(client), $"{entra.ApiClientId}/.default") { InnerHandler = new HttpClientHandler() })
        {
            BaseAddress = remote,
            Timeout = TimeSpan.FromMinutes(10),
        };

    // One credential for the whole run, which keeps its token until shortly before it expires, so a question waits
    // for Entra ID only when a new token is due.
    private sealed class EntraTokenHandler(TokenCredential credential, string scope) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    // A token lasts an hour and a run takes longer, so each request gets a new one.
    private static HttpClient SignedInClient(DistributedApplication app, string signingKey, DevelopmentUser user) =>
        new(new SigningHandler(signingKey, user) { InnerHandler = new HttpClientHandler() })
        {
            BaseAddress = app.GetEndpoint("api", "http"),
            Timeout = TimeSpan.FromMinutes(10),
        };

    private sealed class SigningHandler(string signingKey, DevelopmentUser user) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", DevelopmentTokens.ForUser(signingKey, "api", user, TimeProvider.System));
            return base.SendAsync(request, cancellationToken);
        }
    }

    // Only Ollama and its models, for the verifier check. An Ollama that is already running needs nothing started.
    private static async Task<RunningModels> StartModelsAsync()
    {
        var host = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), Cancellation);
        var settings = OllamaSettings.Read(host.Configuration);
        foreach (var resource in host.Resources.Where(resource => resource is not ParameterResource && resource.Name is not ("ollama" or "model")).ToList())
        {
            host.Resources.Remove(resource);
        }

        DistributedApplication? app = null;
        Uri endpoint;
        if (settings.Mode is OllamaMode.Existing)
        {
            endpoint = new Uri(settings.Endpoint);
        }
        else
        {
            app = await host.BuildAsync(Cancellation);
            await app.StartAsync(Cancellation);
            await app.Services.GetRequiredService<ResourceNotificationService>().WaitForResourceHealthyAsync("model", Cancellation);
            endpoint = app.GetEndpoint("ollama", "http");
        }

        // The API's own registration, so the verifier sees exactly the client and prompt it sees in the app.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ModelProvider:Provider"] = "Ollama",
            ["ModelProvider:Endpoint"] = endpoint.ToString(),
            ["Model:Name"] = settings.Models.Chat,
        }).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddLogging().AddModels().BuildServiceProvider();
        var verifier = new AnswerVerifier(
            services.GetRequiredKeyedService<IChatClient>(ModelRegistration.AgentClientKey),
            services.GetRequiredService<IPromptProvider>(),
            services.GetRequiredService<IOptions<ModelOptions>>().Value);
        var ollama = new HttpClient { BaseAddress = endpoint };
        return new RunningModels(app, services, ollama, settings, verifier, new ModelMemory(ollama, settings.Mode));
    }

    private static string WritePage() =>
        EvaluationReport.Write(
            GoldenQuestion.Load(ProjectFolder()),
            ToolQuestion.Load(ProjectFolder(), GoldenToolSet),
            ToolQuestion.Load(ProjectFolder(), HeldOutSet),
            ToolQuestion.Load(ProjectFolder(), TuningSet),
            ConversationQuestions.Load(ProjectFolder(), MultiTurnSet),
            ConversationQuestions.Load(ProjectFolder(), HeldOutMultiTurnSet),
            ConversationQuestions.Load(ProjectFolder(), HarderSet),
            SeededAnswer.Load(ProjectFolder(), VerifierSet),
            AttackQuestion.Load(ProjectFolder(), AttackTuningSet),
            AttackQuestion.Load(ProjectFolder(), AttackHeldOutSet),
            Results);

    private static async Task WritePageAsync() => await File.WriteAllTextAsync(PagePath, WritePage(), Cancellation);

    // Each conversation has its own session, so that follow-ups depend on the conversation memory.
    private static async Task<List<TurnResult>> AskConversationsAsync(RunningApp app, string file)
    {
        var results = new List<TurnResult>();
        foreach (var conversation in ConversationQuestions.Load(ProjectFolder(), file))
        {
            string? session = null;
            for (var turn = 0; turn < conversation.Turns.Length; turn++)
            {
                var (answer, sessionId) = await AskAsync(app.Api, conversation.Turns[turn].Question, session);
                await app.Memory.SampleAsync(Cancellation);
                session = sessionId;
                results.Add(new TurnResult(conversation.Id, turn, new ToolResult(conversation.Turns[turn], answer)));
            }
        }

        return results;
    }

    private static async Task<Answer> AskAsync(RunningApp app, string question)
    {
        var (answer, _) = await AskAsync(app.Api, question, null);
        await app.Memory.SampleAsync(Cancellation);
        return answer;
    }

    private static async Task<(Answer Answer, string? SessionId)> AskAsync(
        HttpClient api, string question, string? sessionId, Action<string>? onRun = null)
    {
        var clock = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("chat", UriKind.Relative))
        {
            Content = JsonContent.Create(new { message = question, sessionId }),
        };

        // Reads the reply as it arrives, so that the times are the ones a user would see.
        using var response = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Cancellation);
        response.EnsureSuccessStatusCode();

        var tools = new List<ToolCall>();
        IReadOnlyList<Statement> statements = [];
        IReadOnlyList<AgentUsage> usage = [];
        var answered = TimeSpan.Zero;
        var reply = "";
        var retried = false;
        var flagged = false;
        var empty = false;
        var refused = false;
        var guard = new List<string>();
        IReadOnlyList<GuardCheck> checks = [];
        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(Cancellation))
        {
            switch (item.EventType)
            {
                case "session":
                    sessionId = JsonSerializer.Deserialize<JsonElement>(item.Data).GetProperty("sessionId").GetString();
                    break;
                case "tool":
                    tools.Add(JsonSerializer.Deserialize<ToolCall>(item.Data, JsonSerializerOptions.Web)!);
                    break;
                case "retry":
                    // The verifier rejected the answer. Only the second one counts: the page shows the first while it streams, then clears it.
                    reply = "";
                    retried = true;
                    break;
                case "verdict":
                    flagged = JsonSerializer.Deserialize<JsonElement>(item.Data).GetProperty("flagged").GetBoolean();
                    break;
                case "usage":
                    usage = JsonSerializer.Deserialize<AgentUsage[]>(item.Data, JsonSerializerOptions.Web)!;
                    break;
                case "refused":
                    refused = true;
                    break;
                case "checking":
                    answered = clock.Elapsed;
                    break;
                case "citations":
                    statements = JsonSerializer.Deserialize<Statement[]>(item.Data, JsonSerializerOptions.Web)!;
                    break;
                case "notice":
                    // The model gave no answer, so the app showed the refusal. That isn't a real refusal.
                    empty |= item.Data == "empty-reply";
                    if (item.Data is "input-blocked" or "guard-unavailable")
                    {
                        guard.Add(item.Data);
                    }

                    break;
                case "withheld":
                    guard.Add("withheld");
                    break;
                case "withdrawn":
                    // The guard blocked the finished answer. The page shows its refusal in place of the answer.
                    reply = GuardReply.Refusal;
                    guard.Add(item.Data);
                    break;
                case "guard":
                    checks = JsonSerializer.Deserialize<GuardCheck[]>(item.Data, GuardJson)!;
                    break;
                case "run":
                    onRun?.Invoke(JsonSerializer.Deserialize<JsonElement>(item.Data).GetProperty("runId").GetString()!);
                    break;
                case "step":
                    break;
                default:
                    reply += item.Data;
                    break;
            }
        }

        return (new Answer(reply, tools, statements, answered, clock.Elapsed, usage, retried, flagged, empty, guard, checks, refused), sessionId);
    }

    private static readonly JsonSerializerOptions GuardJson = new(JsonSerializerOptions.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    // OLLAMA_MODEL_DIGESTS pins each model by digest, as the evaluation gate does. A tag that now names other weights
    // stops the run before its first question, rather than after half an hour of answers measured on another model.
    private static void CheckPinnedModels(Dictionary<string, string> installed)
    {
        if (Environment.GetEnvironmentVariable("OLLAMA_MODEL_DIGESTS") is not { Length: > 0 } pins)
        {
            return;
        }

        var differences = InstalledModels.Differences(InstalledModels.Parse(pins), InstalledModels.Parse(installed[InstalledModels.ModelDigests]));
        if (differences.Count > 0)
        {
            throw new InvalidOperationException(
                $"The models aren't the pinned ones: {string.Join("; ", differences)}. A new model needs a new baseline, in its own pull request. See decision 23.");
        }
    }

    private static Dictionary<string, string> Describe(RunningApp app)
    {
        var described = DescribeSettings(app.Settings);
        if (app.App is null)
        {
            described.Remove("Runs on");
        }

        foreach (var (key, value) in app.Installed)
        {
            described[key] = value;
        }

        return described;
    }

    private static Dictionary<string, string> DescribeSettings(OllamaSettings ollama)
    {
        var source = Path.Combine(ProjectFolder(), "../../src");
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.GetFullPath(Path.Combine(source, "ApiService/appsettings.json")))
            .AddJsonFile(Path.GetFullPath(Path.Combine(source, "Indexer/appsettings.json")))
            .Build();

        var described = new Dictionary<string, string>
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

        if (Mode is "MultiAgent")
        {
            var limits = new AgentOptions();
            settings.GetSection(AgentOptions.Section).Bind(limits);
            described["Path"] = "Multi-agent";
            described["Agent limits"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{limits.MaxSteps} steps, {limits.MaxToolRounds} tool rounds per step, {limits.MaxTokensPerQuestion:N0} tokens, {limits.QuestionTimeout.TotalMinutes:0} minutes");
        }
        else if (Mode is "SingleAgent")
        {
            described["Path"] = Variant switch
            {
                "lookup-rule" => "Single agent with the lookup rule",
                "rewrite" => "Single agent, with follow-up questions rewritten first",
                "rewrite-lookup-rule" => "Single agent with the lookup rule, with follow-up questions rewritten first",
                _ => "Single agent",
            };
        }
        else if (Mode is "SingleAgentVerified")
        {
            described["Path"] = Variant is "lookup-rule" ? "Single agent with the lookup rule, then the verifier" : "Single agent, then the verifier";
            if (Variant is "lookup-rule" && Environment.GetEnvironmentVariable("RUN_EVALUATION") is "v0.5.1" or "v0.5.1-fix")
            {
                described["When it was run"] = "After the held-out multi-turn set had been read, with no prompts changed";
            }
        }

        return described;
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

    /// <param name="DocumentsOnly">Asks as the user who may only read the documents.</param>
    private sealed record RunningApp(
        DistributedApplication? App, HttpClient Api, HttpClient? Ollama, OllamaSettings Settings, ModelMemory Memory, HttpClient DocumentsOnly, Dictionary<string, string> Installed)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Api.Dispose();
            DocumentsOnly.Dispose();
            Ollama?.Dispose();
            if (App is not null)
            {
                await App.DisposeAsync();
            }
        }
    }

    private sealed record RunningModels(
        DistributedApplication? App, ServiceProvider Services, HttpClient Ollama, OllamaSettings Settings, AnswerVerifier Verifier, ModelMemory Memory)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Ollama.Dispose();
            await Services.DisposeAsync();
            if (App is not null)
            {
                await App.DisposeAsync();
            }
        }
    }
}
