var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../ApiService/ApiService.csproj")
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Web/Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
