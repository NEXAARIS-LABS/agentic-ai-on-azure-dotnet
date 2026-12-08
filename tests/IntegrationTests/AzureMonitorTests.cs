using AgenticAi.ServiceDefaults;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// Telemetry to Application Insights, as in Azure: only when its connection string is set, and signed in with the
/// service's managed identity. The connection string is made up and nothing is sent.
/// </summary>
public class AzureMonitorTests
{
    private const string ConnectionString = "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://ingestion.example.test/";

    [Fact]
    public async Task Sends_to_application_insights_with_the_managed_identity_when_configured()
    {
        await using var app = Build(new()
        {
            [ServiceDefaultsExtensions.ApplicationInsightsSetting] = ConnectionString,
            [ServiceDefaultsExtensions.ManagedIdentitySetting] = "33333333-3333-3333-3333-333333333333",
        });

        var options = app.Services.GetRequiredService<IOptionsMonitor<AzureMonitorOptions>>().Get(Options.DefaultName);

        Assert.Equal(ConnectionString, options.ConnectionString);
        Assert.IsType<ManagedIdentityCredential>(options.Credential);
        Assert.False(options.EnableLiveMetrics);
    }

    [Fact]
    public async Task Keeps_query_strings_redacted_when_sending_to_application_insights()
    {
        await using var app = Build(new() { [ServiceDefaultsExtensions.ApplicationInsightsSetting] = ConnectionString });

        // The distro reads these when its options are built, and turns redaction off if they are unset.
        _ = app.Services.GetRequiredService<IOptionsMonitor<AzureMonitorOptions>>().Get(Options.DefaultName);
        var configuration = app.Services.GetRequiredService<IConfiguration>();

        Assert.All(ServiceDefaultsExtensions.QueryRedactionSettings, setting => Assert.Equal("false", configuration[setting]));
    }

    [Fact]
    public async Task Sends_nothing_to_application_insights_when_not_configured()
    {
        await using var app = Build([]);

        var options = app.Services.GetRequiredService<IOptionsMonitor<AzureMonitorOptions>>().Get(Options.DefaultName);

        Assert.Null(options.ConnectionString);
        Assert.Null(options.Credential);
    }

    private static WebApplication Build(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddServiceDefaults();
        return builder.Build();
    }
}
