using AgenticAi.DatabaseMigrator;
using AgenticAi.ServiceDefaults;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOptions<MigrationOptions>().BindConfiguration(MigrationOptions.Section).ValidateDataAnnotations();
builder.Services.AddSingleton<Migrator>();

using var host = builder.Build();
await host.StartAsync();

// Runs once and stops, like the indexer.
var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var succeeded = await host.Services.GetRequiredService<Migrator>().RunAsync(
    builder.Configuration.GetConnectionString("business")
        ?? throw new InvalidOperationException("The connection string 'business' is missing."),
    stopping);

await host.StopAsync();
return succeeded ? 0 : 1;
