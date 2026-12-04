using AgenticAi.AppHost;

var builder = DistributedApplication.CreateBuilder(args);

var blobs = builder.AddAzureStorage("storage").RunAsEmulator().AddBlobs("blobs");
var knowledge = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "0.8.7-pg17")
    .WithDataVolume()
    .AddDatabase("knowledge");

// Runs once at start-up. Restart it from the dashboard after changing the sample documents.
var indexer = builder.AddDotnetProject("indexer", "../Indexer/Indexer.csproj")
    .WithReference(blobs).WaitFor(blobs)
    .WithReference(knowledge).WaitFor(knowledge)
    .WithSampleDocuments(blobs, Path.Combine(builder.AppHostDirectory, "../../samples/documents"));

var api = builder.AddDotnetProject("api", "../ApiService/ApiService.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(knowledge)
    .WaitForCompletion(indexer);

if (builder.Configuration["ModelProvider:Provider"] == "Foundry")
{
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
    // Ollama silently cuts off text that doesn't fit its context, and the default is small.
    var ollama = builder.AddOllama("ollama").WithDataVolume().WithEnvironment("OLLAMA_CONTEXT_LENGTH", "8192");
    var chatModel = ollama.AddModel("model", LocalModels.Chat);
    var embeddingModel = ollama.AddModel("embedding", LocalModels.Embedding);

    api.WithEnvironment("Model__Name", LocalModels.Chat).WaitFor(chatModel);
    foreach (var service in new[] { api, indexer })
    {
        service.WithEnvironment("ModelProvider__Provider", "Ollama")
            .WithEnvironment("ModelProvider__Endpoint", ollama.GetEndpoint("http"))
            .WithEnvironment("Embedding__Model", LocalModels.Embedding)
            .WaitFor(embeddingModel);
    }
}

builder.AddDotnetProject("web", "../Web/Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
