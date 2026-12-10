using System.Globalization;
using AgenticAi.AppHost;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

var blobs = builder.AddAzureStorage("storage").RunAsEmulator().AddBlobs("blobs");
var knowledge = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "0.8.7-pg17")
    .WithDataVolume()
    .AddDatabase("knowledge");

// Documents and tickets that hide instructions to the assistant, only for the attack runs, with Samples:Attacks set to
// true. They change what the other sets' questions find, so those are never run with them. See decision 22.
var attacks = builder.Configuration.GetValue<bool>("Samples:Attacks");
string[] documents = attacks ? ["../../samples/documents", "../../samples/attack-documents"] : ["../../samples/documents"];

// Runs once at start-up. Restart it from the dashboard after changing the sample documents.
var indexer = builder.AddDotnetProject("indexer", "../Indexer/Indexer.csproj")
    .WithReference(blobs).WaitFor(blobs)
    .WithReference(knowledge).WaitFor(knowledge)
    .WithSampleDocuments(blobs, [.. documents.Select(folder => Path.Combine(builder.AppHostDirectory, folder))]);

// The labelled development users by default, or Entra ID with Auth:Mode set to Entra. See decision 21.
var signIn = SignIn.Read(builder);

// The API doesn't wait for the data tools, so that document questions work even when they are down.
var dataTools = builder.AddBusinessData(signIn, attacks);

// Conversation memory and the agents' checkpoints.
var memory = builder.AddMemory();

var api = builder.AddDotnetProject("api", "../ApiService/ApiService.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(knowledge)
    .WithReference(dataTools)
    .WithReference(memory)
    .WaitFor(memory)
    .WaitForCompletion(indexer);
signIn.Configure(api, "api", "mcp");

// Each user's questions a minute and tokens a day. Passed on only when set, as the evaluation does so that a run isn't
// throttled.
foreach (var limit in new[] { "QuestionsPerMinute", "DailyTokens" })
{
    if (builder.Configuration[$"Limits:{limit}"] is { } value)
    {
        api.WithEnvironment($"Limits__{limit}", value);
    }
}

// The path, SingleAgent, SingleAgentVerified or MultiAgent, and whether the single agent has the lookup rule. Both default by
// model profile, as decision 20 sets out. Chat:Mode and Chat:LookupRule override them.
var chatMode = builder.Configuration["Chat:Mode"];
var lookupRule = builder.Configuration["Chat:LookupRule"];

if (builder.Configuration["ModelProvider:Provider"] == "Foundry")
{
    // Foundry's models are large, like local-gpu's, so they get its defaults.
    var large = OllamaSettings.ReadProfile(builder.Configuration, "local-gpu");
    chatMode ??= large.ChatMode;
    lookupRule ??= large.LookupRule.ToString();

    api.WithEnvironment("Model__Name", builder.Configuration["Model:Name"])
        // Off unless asked for, because some reasoning models reject temperature and top_p.
        .WithEnvironment("Model__AcceptsSampling", builder.Configuration["Model:AcceptsSampling"] ?? "false");

    // Only when set: without it the model uses its own default effort.
    if (builder.Configuration["Model:ReasoningEffort"] is { Length: > 0 } effort)
    {
        api.WithEnvironment("Model__ReasoningEffort", effort);
    }

    foreach (var service in new[] { api, indexer })
    {
        service.WithEnvironment("ModelProvider__Provider", "Foundry")
            .WithEnvironment("ModelProvider__Endpoint", builder.Configuration["ModelProvider:Endpoint"])
            .WithEnvironment("Embedding__Model", builder.Configuration["Embedding:Model"])
            .WithEnvironment("Embedding__DocumentPrefix", "")
            .WithEnvironment("Embedding__QueryPrefix", "");
    }
}
else
{
    var settings = OllamaSettings.Read(builder.Configuration);
    chatMode ??= settings.Models.ChatMode;
    lookupRule ??= settings.Models.LookupRule.ToString();
    api.WithEnvironment("Model__Name", settings.Models.Chat);
    foreach (var service in new[] { api, indexer })
    {
        service.WithEnvironment("ModelProvider__Provider", "Ollama")
            .WithEnvironment("Embedding__Model", settings.Models.Embedding);
    }

    if (settings.Mode is OllamaMode.Existing)
    {
        api.WithEnvironment("ModelProvider__Endpoint", settings.Endpoint);
        indexer.WithEnvironment("ModelProvider__Endpoint", settings.Endpoint);
    }
    else
    {
        var ollama = builder.AddOllama("ollama").WithDataVolume();
        if (settings.ImageTag is { } tag)
        {
            ollama.WithImageTag(tag);
        }

        if (settings.ImageDigest is { } digest)
        {
            // Aspire adds the "sha256:" itself.
            ollama.WithImageSHA256(digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest["sha256:".Length..] : digest);
        }

        if (settings.Mode is OllamaMode.Gpu)
        {
            // Two requests at once, each with its own cache, so that the guard's checks run beside the agent's calls
            // instead of queuing behind them and pushing their prompts out of the cache. See decision 22.
            ollama.WithGPUSupport().WithEnvironment("OLLAMA_NUM_PARALLEL", "2");
        }

        var embeddingModel = ollama.AddModel("embedding", settings.Models.Embedding);
        api.WaitFor(ollama.AddModel("model", settings.Models.Chat));
        foreach (var service in new[] { api, indexer })
        {
            service.WithEnvironment("ModelProvider__Endpoint", ollama.GetEndpoint("http")).WaitFor(embeddingModel);
        }
    }
}

api.WithEnvironment("Chat__Mode", chatMode).WithEnvironment("Chat__LookupRule", lookupRule);

// The guard: Off; Local for the prompt-injection classifier, with the chat model checking the profile's targets after it;
// or Azure for Azure AI Content Safety. It defaults by profile, as decision 22 sets out, and ContentSafety:Provider
// overrides it. Foundry has no local guard.
var foundry = builder.Configuration["ModelProvider:Provider"] == "Foundry";
var guardProfile = foundry ? null : OllamaSettings.Read(builder.Configuration).Models;
var contentSafety = foundry ? builder.Configuration["ContentSafety:Provider"] ?? "Off" : ContentSafety(builder.Configuration, guardProfile!);
api.WithEnvironment("ContentSafety__Provider", contentSafety);
if (contentSafety == "Local" && guardProfile is not null)
{
    // The classifier is downloaded the first time, about 705 MB, and checked against its checksums.
    api.WithClassifier(Classifier.Read(builder.Configuration));
    var checks = GuardChecks(builder.Configuration, guardProfile);
    for (var index = 0; index < checks.Length; index++)
    {
        api.WithEnvironment($"ContentSafety__ChatModelChecks__{index}", checks[index]);
    }

    var classifierChecks = Targets(builder.Configuration["ContentSafety:ClassifierChecks"]) ?? guardProfile.ClassifierChecks ?? [];
    for (var index = 0; index < classifierChecks.Length; index++)
    {
        api.WithEnvironment($"ContentSafety__Classifier__Checks__{index}", classifierChecks[index]);
    }

    if ((builder.Configuration["ContentSafety:ClassifierRetrievedThreshold"]
        ?? guardProfile.ClassifierRetrievedThreshold?.ToString(CultureInfo.InvariantCulture)) is { } retrievedThreshold)
    {
        api.WithEnvironment("ContentSafety__Classifier__RetrievedThreshold", retrievedThreshold);
    }
}

// Only the evaluation turns this on: it sends each reply's guard checks, with their scores, to the caller.
if (builder.Configuration["ContentSafety:ReportChecks"] is { } reportChecks)
{
    api.WithEnvironment("ContentSafety__ReportChecks", reportChecks);
}

if (contentSafety == "Azure")
{
    api.WithEnvironment("ContentSafety__Endpoint", builder.Configuration["ContentSafety:Endpoint"]);
}

// The version 0.5.1 experiment that wasn't kept, off unless set. See decision 20.
if (builder.Configuration["Chat:RewriteFollowUps"] is { } rewrite)
{
    api.WithEnvironment("Chat__RewriteFollowUps", rewrite);
}

var web = builder.AddDotnetProject("web", "../Web/Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);
signIn.Configure(web, "web", "api");

// The page's name, description, footer link and example questions, and what the header shows about the user, passed on
// only when set. An empty value is passed too, so that the footer link can be removed.
foreach (var section in new[] { "Branding", "Header" })
{
    foreach (var (key, value) in builder.Configuration.GetSection(section).AsEnumerable())
    {
        if (value is not null)
        {
            web.WithEnvironment(key.Replace(":", "__", StringComparison.Ordinal), value);
        }
    }
}

// Entra ID signs in over HTTPS only, at the address the setup script registered. This needs a trusted developer
// certificate: dotnet dev-certs https --trust.
if (signIn.IsEntra)
{
    web.WithHttpsEndpoint(port: SignIn.EntraWebPort, name: "https");
}

builder.Build().Run();

static string ContentSafety(IConfiguration configuration, ModelProfile profile) =>
    configuration["ContentSafety:Provider"] ?? profile.ContentSafety;

// The targets the chat model also checks: the profile's, or ContentSafety:ChatModelChecks as a comma-separated list, with
// "none" for the classifier alone. The evaluation uses it to compare the guard's configurations on the same code.
static string[] GuardChecks(IConfiguration configuration, ModelProfile profile) =>
    Targets(configuration["ContentSafety:ChatModelChecks"]) ?? profile.GuardChecks ?? [];

// A comma-separated list of targets, "none" for none, or null if unset. ContentSafety:ClassifierChecks uses it too, so
// that the evaluation can limit the classifier to questions.
static string[]? Targets(string? list) => list switch
{
    null => null,
    "none" => [],
    _ => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
};
