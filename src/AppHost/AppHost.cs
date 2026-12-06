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
        if (settings.Mode is OllamaMode.Gpu)
        {
            ollama.WithGPUSupport();
        }

        var embeddingModel = ollama.AddModel("embedding", settings.Models.Embedding);
        api.WaitFor(ollama.AddModel("model", settings.Models.Chat));

        // The guard model is downloaded only when it is used.
        if (ContentSafety(builder.Configuration, settings.Models) == "Local" && settings.Models.Guard is { } guard)
        {
            api.WaitFor(ollama.AddModel("guard", guard));
        }
        foreach (var service in new[] { api, indexer })
        {
            service.WithEnvironment("ModelProvider__Endpoint", ollama.GetEndpoint("http")).WaitFor(embeddingModel);
        }
    }
}

api.WithEnvironment("Chat__Mode", chatMode).WithEnvironment("Chat__LookupRule", lookupRule);

// The guard: Off, Local for the profile's Granite Guardian model, or Azure for Azure AI Content Safety. It defaults by
// profile, as decision 22 sets out, and ContentSafety:Provider overrides it. Foundry has no local guard.
var foundry = builder.Configuration["ModelProvider:Provider"] == "Foundry";
var guardProfile = foundry ? null : OllamaSettings.Read(builder.Configuration).Models;
var contentSafety = foundry ? builder.Configuration["ContentSafety:Provider"] ?? "Off" : ContentSafety(builder.Configuration, guardProfile!);
api.WithEnvironment("ContentSafety__Provider", contentSafety);
if (contentSafety == "Local" && guardProfile is not null)
{
    api.WithEnvironment("ContentSafety__Model", guardProfile.Guard)
        .WithEnvironment("ContentSafety__GuardianVersion", guardProfile.GuardianVersion.ToString(CultureInfo.InvariantCulture));
}
else if (contentSafety == "Azure")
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

// Entra ID signs in over HTTPS only, at the address the setup script registered. This needs a trusted developer
// certificate: dotnet dev-certs https --trust.
if (signIn.IsEntra)
{
    web.WithHttpsEndpoint(port: SignIn.EntraWebPort, name: "https");
}

builder.Build().Run();

static string ContentSafety(IConfiguration configuration, ModelProfile profile) =>
    configuration["ContentSafety:Provider"] ?? profile.ContentSafety;
