var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../ApiService/ApiService.csproj")
    .WithHttpHealthCheck("/health");

if (builder.Configuration["ModelProvider:Provider"] == "Foundry")
{
    api.WithEnvironment("ModelProvider__Provider", "Foundry")
        .WithEnvironment("ModelProvider__Endpoint", builder.Configuration["ModelProvider:Endpoint"])
        .WithEnvironment("Model__Name", builder.Configuration["Model:Name"])
        // Off unless asked for, because some reasoning models reject temperature and top_p.
        .WithEnvironment("Model__AcceptsSampling", builder.Configuration["Model:AcceptsSampling"] ?? "false");
}
else
{
    const string ModelName = "llama3.2:3b";
    var ollama = builder.AddOllama("ollama").WithDataVolume();
    var model = ollama.AddModel("model", ModelName);

    api.WithEnvironment("ModelProvider__Provider", "Ollama")
        .WithEnvironment("ModelProvider__Endpoint", ollama.GetEndpoint("http"))
        .WithEnvironment("Model__Name", ModelName)
        .WaitFor(model);
}

builder.AddDotnetProject("web", "../Web/Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
