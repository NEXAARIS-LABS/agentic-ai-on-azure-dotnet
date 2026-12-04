using AgenticAi.Application.Knowledge;
using AgenticAi.Infrastructure.Knowledge;
using AgenticAi.ServiceDefaults;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddIndexing();

using var host = builder.Build();
await host.StartAsync();

// Runs once and stops, so that it can also run as a scheduled job.
var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var result = await host.Services.GetRequiredService<IndexingUseCase>().RunAsync(stopping);
Console.WriteLine(result);

await host.StopAsync();
return result.Failed == 0 ? 0 : 1;
