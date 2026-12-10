using System.Text.Json;
using AgenticAi.AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace AgenticAi.DataTests;

/// <summary>How the app answers by default on each model profile, as decision 20 sets out. Starts nothing.</summary>
public class ChatModeTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("SingleAgent", "True", "--Ollama:Profile=small")]
    [InlineData("SingleAgent", "True", "--Ollama:Profile=local-gpu")]
    [InlineData("MultiAgent", "True", "--Ollama:Profile=small", "--Chat:Mode=MultiAgent")]
    [InlineData("SingleAgentVerified", "True", "--Ollama:Profile=local-gpu", "--Chat:Mode=SingleAgentVerified")]
    [InlineData("SingleAgent", "false", "--Ollama:Profile=local-gpu", "--Chat:Mode=SingleAgent", "--Chat:LookupRule=false")]
    [InlineData("SingleAgent", "True", "--ModelProvider:Provider=Foundry", "--Model:Name=chat", "--Embedding:Model=embedding")]
    [InlineData("SingleAgent", "False", "--Ollama:Profile=custom", "--ModelProfiles:custom:Chat=chat", "--ModelProfiles:custom:Embedding=embedding", "--ModelProfiles:custom:ChatMode=SingleAgent")]
    public async Task Gives_the_api_the_profiles_defaults_unless_others_are_chosen(string mode, string lookupRule, params string[] args)
    {
        var environment = await EnvironmentAsync(args);

        Assert.Equal(mode, environment["Chat__Mode"]);
        Assert.Equal(lookupRule, environment["Chat__LookupRule"]);
    }

    [Fact]
    public async Task Passes_the_rewrite_to_the_api_only_when_set()
    {
        var on = await EnvironmentAsync("--Chat:RewriteFollowUps=true");
        var off = await EnvironmentAsync();

        Assert.Equal("true", on["Chat__RewriteFollowUps"]);
        Assert.DoesNotContain("Chat__RewriteFollowUps", off.Keys);
    }

    [Fact]
    public async Task Passes_the_reasoning_effort_to_the_api_on_foundry_only_when_set()
    {
        string[] foundry = ["--ModelProvider:Provider=Foundry", "--Model:Name=chat", "--Embedding:Model=embedding"];
        var on = await EnvironmentAsync([.. foundry, "--Model:ReasoningEffort=Low"]);
        var off = await EnvironmentAsync(foundry);

        Assert.Equal("Low", on["Model__ReasoningEffort"]);
        Assert.DoesNotContain("Model__ReasoningEffort", off.Keys);
    }

    [Fact]
    public async Task Passes_the_usage_limits_to_the_api_only_when_set()
    {
        var on = await EnvironmentAsync("--Limits:QuestionsPerMinute=1000", "--Limits:DailyTokens=100000000");
        var off = await EnvironmentAsync();

        Assert.Equal("1000", on["Limits__QuestionsPerMinute"]);
        Assert.Equal("100000000", on["Limits__DailyTokens"]);
        Assert.DoesNotContain(off.Keys, key => key.StartsWith("Limits__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Adds_the_attack_tickets_only_when_asked()
    {
        var on = await EnvironmentOfAsync("migrator", "--Samples:Attacks=true");
        var off = await EnvironmentOfAsync("migrator");

        Assert.Equal("true", on["Migration__AttackData"]);
        Assert.DoesNotContain("Migration__AttackData", off.Keys);
    }

    [Theory]
    [InlineData("Local", "RetrievedText", "--Ollama:Profile=small")]
    [InlineData("Local", "RetrievedText", "--Ollama:Profile=local-gpu")]
    [InlineData("Off", "", "--Ollama:Profile=local-gpu", "--ContentSafety:Provider=Off")]
    [InlineData("Off", "", "--ModelProvider:Provider=Foundry", "--Model:Name=chat", "--Embedding:Model=embedding")]
    [InlineData("Local", "", "--Ollama:Profile=local-gpu", "--ContentSafety:ChatModelChecks=none")]
    [InlineData("Local", "RetrievedText", "--Ollama:Profile=local-gpu", "--ContentSafety:ChatModelChecks=RetrievedText")]
    public async Task Gives_the_api_the_profiles_guard_unless_another_is_chosen(string provider, string checks, params string[] args)
    {
        var environment = await EnvironmentAsync(args);

        Assert.Equal(provider, environment["ContentSafety__Provider"]);
        Assert.Equal(
            checks,
            string.Join(",", environment.Where(pair => pair.Key.StartsWith("ContentSafety__ChatModelChecks__", StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value)));
        Assert.Equal(provider == "Local", environment.ContainsKey("ContentSafety__Classifier__ModelSha256"));
    }

    [Theory]
    [InlineData("UserInput", null, "--Ollama:Profile=local-gpu")]
    [InlineData("", null, "--Ollama:Profile=small")]
    [InlineData("UserInput,RetrievedText", null, "--Ollama:Profile=local-gpu", "--ContentSafety:ClassifierChecks=UserInput,RetrievedText")]
    [InlineData("", "0.95", "--Ollama:Profile=small", "--ContentSafety:ClassifierRetrievedThreshold=0.95")]
    public async Task Gives_the_classifier_its_targets_and_threshold_for_retrieved_text_when_chosen(
        string checks, string? threshold, params string[] args)
    {
        var environment = await EnvironmentAsync(args);

        Assert.Equal(
            checks,
            string.Join(",", environment.Where(pair => pair.Key.StartsWith("ContentSafety__Classifier__Checks__", StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value)));
        Assert.Equal(threshold, environment.GetValueOrDefault("ContentSafety__Classifier__RetrievedThreshold") as string);
    }

    [Fact]
    public async Task Reports_the_guards_checks_only_when_the_evaluation_asks()
    {
        var on = await EnvironmentAsync("--ContentSafety:ReportChecks=true");
        var off = await EnvironmentAsync();

        Assert.Equal("true", on["ContentSafety__ReportChecks"]);
        Assert.DoesNotContain("ContentSafety__ReportChecks", off.Keys);
    }

    [Fact]
    public async Task Gives_the_api_the_azure_guards_endpoint_also_when_the_evaluation_asks_for_its_checks()
    {
        const string Endpoint = "https://content-safety.example.test/";
        var plain = await EnvironmentAsync("--ContentSafety:Provider=Azure", $"--ContentSafety:Endpoint={Endpoint}");
        var reporting = await EnvironmentAsync("--ContentSafety:Provider=Azure", $"--ContentSafety:Endpoint={Endpoint}", "--ContentSafety:ReportChecks=true");

        Assert.Equal(Endpoint, plain["ContentSafety__Endpoint"]);
        Assert.Equal(Endpoint, reporting["ContentSafety__Endpoint"]);
        Assert.Equal("true", reporting["ContentSafety__ReportChecks"]);
    }

    [Theory]
    [InlineData("local-gpu", "2")]
    [InlineData("small", null)]
    public async Task Lets_ollama_serve_two_requests_at_once_on_the_graphics_card(string profile, string? parallel)
    {
        var environment = await EnvironmentOfAsync("ollama", $"--Ollama:Profile={profile}", $"--Ollama:Mode={(profile == "small" ? "Cpu" : "Gpu")}");

        Assert.Equal(parallel, environment.GetValueOrDefault("OLLAMA_NUM_PARALLEL") as string);
    }

    [Fact]
    public async Task Pins_the_ollama_image_by_tag_and_digest_only_when_asked()
    {
        const string Digest = "8262851b2846b87c649eddf3e76beb270c52f4d1bc94559f47efde16b0841551";
        var tagged = await OllamaImageAsync("--Ollama:ImageTag=0.34.4");
        var pinned = await OllamaImageAsync("--Ollama:ImageTag=0.34.4", $"--Ollama:ImageDigest=sha256:{Digest}");
        var unpinned = await OllamaImageAsync();

        Assert.Equal(("0.34.4", null), (tagged.Tag, tagged.SHA256));
        // The digest names one image exactly, so Aspire drops the tag.
        Assert.Equal(("ollama/ollama", Digest), (pinned.Image, pinned.SHA256));
        Assert.Null(unpinned.SHA256);
    }

    [Fact]
    public void Pins_the_classifier_to_a_revision_with_a_checksum_for_each_file()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "AppHost", "appsettings.json")));
        var classifier = settings.RootElement.GetProperty("Classifier");

        Assert.Matches("^[0-9a-f]{40}$", classifier.GetProperty("Revision").GetString());
        Assert.All(classifier.GetProperty("Files").EnumerateArray(), file =>
        {
            Assert.Matches("^[0-9a-f]{64}$", file.GetProperty("Sha256").GetString());
            Assert.True(file.GetProperty("Bytes").GetInt64() > 0);
        });
    }

    [Fact]
    public void A_fresh_clone_uses_the_small_profile()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "AppHost", "appsettings.json")));

        Assert.Equal("small", settings.RootElement.GetProperty("Ollama").GetProperty("Profile").GetString());
        Assert.False(settings.RootElement.TryGetProperty("Chat", out _), "A Chat:Mode in the settings would override every profile.");
    }

    private static async Task<ContainerImageAnnotation> OllamaImageAsync(params string[] args)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), ["--Ollama:Mode=Cpu", .. args], Cancellation);
        return builder.Resources.Single(item => item.Name == "ollama").Annotations.OfType<ContainerImageAnnotation>().Single();
    }

    // The API's environment variables as the AppHost sets them.
    [Fact]
    public async Task Passes_the_branding_to_the_web_app_only_when_set()
    {
        var on = await EnvironmentOfAsync("web", "--Branding:Name=Example Help Desk", "--Branding:FooterText=", "--Branding:FooterUrl=", "--Branding:DocumentExamples:0=Where is the office?");
        var off = await EnvironmentOfAsync("web");

        Assert.Equal("Example Help Desk", on["Branding__Name"]);
        Assert.Equal("", on["Branding__FooterText"]);
        Assert.Equal("", on["Branding__FooterUrl"]);
        Assert.Equal("Where is the office?", on["Branding__DocumentExamples__0"]);
        Assert.DoesNotContain(off.Keys, key => key.StartsWith("Branding__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stops_the_cosmos_db_emulator_sending_usage_data()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), [], Cancellation);
        var cosmos = builder.Resources.Single(item => item.Name == "cosmos");
        var context = new EnvironmentCallbackContext(
            new DistributedApplicationExecutionContext(DistributedApplicationOperation.Run), cosmos, cancellationToken: Cancellation);
        foreach (var callback in cosmos.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        Assert.Equal("false", context.EnvironmentVariables["ENABLE_TELEMETRY"]);
    }

    [Fact]
    public async Task Passes_the_header_setting_to_the_web_app_only_when_set()
    {
        var on = await EnvironmentOfAsync("web", "--Header:ShowSignInAddress=false");
        var off = await EnvironmentOfAsync("web");

        Assert.Equal("false", on["Header__ShowSignInAddress"]);
        Assert.DoesNotContain(off.Keys, key => key.StartsWith("Header__", StringComparison.Ordinal));
    }

    private static Task<Dictionary<string, object>> EnvironmentAsync(params string[] args) => EnvironmentOfAsync("api", args);

    private static async Task<Dictionary<string, object>> EnvironmentOfAsync(string resource, params string[] args)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(SampleDocuments), args, Cancellation);
        var api = builder.Resources.OfType<IResourceWithEnvironment>().Single(item => item.Name == resource);

        // Publish mode describes references without allocating their endpoints, so nothing needs to run.
        var context = new EnvironmentCallbackContext(
            new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish), api, cancellationToken: Cancellation);
        foreach (var callback in api.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        return context.EnvironmentVariables;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "AgenticAi.slnx")))
        {
            directory = directory.Parent ?? throw new DirectoryNotFoundException("The repository root wasn't found.");
        }

        return directory.FullName;
    }
}
