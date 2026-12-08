using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace AgenticAi.ServiceDefaults;

/// <summary>Telemetry, health checks and service discovery shared by every service.</summary>
public static class ServiceDefaultsExtensions
{
    private const string ReadinessPath = "/health";
    private const string LivenessPath = "/alive";

    /// <summary>The port, such as 8081, on which every environment serves the health endpoints. Unset locally.</summary>
    public const string HealthPortSetting = "Health:Port";

    /// <summary>Application Insights' connection string, set in Azure. It names the resource; it holds no key that works, because local auth is off.</summary>
    public const string ApplicationInsightsSetting = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>The client id of the service's user-assigned managed identity, which signs in to Application Insights.</summary>
    public const string ManagedIdentitySetting = "AZURE_CLIENT_ID";

    /// <summary>The OpenTelemetry switches that turn off the redaction of URL query strings, for ASP.NET Core and HttpClient.</summary>
    public static readonly string[] QueryRedactionSettings =
    [
        "OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION",
        "OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION",
    ];

    // Every activity source and meter in this solution has a name that starts like this.
    private const string OwnTelemetry = "AgenticAi.*";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(OwnTelemetry))
            .WithTracing(tracing => tracing
                .AddSource(OwnTelemetry)
                // The MCP SDK records tool names and methods, never arguments or results.
                .AddSource("Experimental.ModelContextProtocol")
                .AddAspNetCoreInstrumentation(options => options.Filter = context =>
                    !context.Request.Path.StartsWithSegments(ReadinessPath)
                    && !context.Request.Path.StartsWithSegments(LivenessPath))
                .AddHttpClientInstrumentation());

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        // In Azure, traces, metrics and logs also go to Application Insights, signed in with the service's managed
        // identity, because the resource accepts no keys.
        if (!string.IsNullOrWhiteSpace(builder.Configuration[ApplicationInsightsSetting]))
        {
            // The distro turns off the redaction of URL query strings unless these are set, so set them, to keep
            // whatever a query holds out of the traces.
            foreach (var setting in QueryRedactionSettings)
            {
                builder.Configuration[setting] ??= "false";
            }

            var identity = builder.Configuration[ManagedIdentitySetting];
            telemetry.UseAzureMonitor(options =>
            {
                options.ConnectionString = builder.Configuration[ApplicationInsightsSetting];
                options.Credential = new ManagedIdentityCredential(string.IsNullOrEmpty(identity)
                    ? ManagedIdentityId.SystemAssigned
                    : ManagedIdentityId.FromUserAssignedClientId(identity));
                // Live Metrics streams to a second endpoint and isn't needed for a session's evidence.
                options.EnableLiveMetrics = false;
            });
        }

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        // In Azure the health endpoints have a port of their own, which Container Apps' probes call and its ingress
        // never forwards to. They are served first, before sign-in, and only on that port.
        if (builder.Configuration.GetValue<int?>(HealthPortSetting) is int port)
        {
            builder.Services.AddSingleton<IStartupFilter>(new HealthPortStartupFilter(port));
        }

        // No default HTTP retries: repeating a model call would pay for the same prompt twice.
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http => http.AddServiceDiscovery());

        return builder;
    }

    /// <summary>
    /// Maps the health endpoints on the app's own port, in development only, because they are public, and only when no
    /// health port is set. With one, in any environment, they are served on that port alone.
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        if (app.Environment.IsDevelopment() && app.Configuration.GetValue<int?>(HealthPortSetting) is null)
        {
            // Open even where every other endpoint needs sign-in, so that Aspire can check the service.
            app.MapHealthChecks(ReadinessPath).AllowAnonymous();
            app.MapHealthChecks(LivenessPath, new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") }).AllowAnonymous();
        }

        return app;
    }

    /// <summary>Puts the health endpoints at the start of the pipeline, answering only on the health port.</summary>
    internal sealed class HealthPortStartupFilter(int port) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // UseHealthChecks with a port compares the connection's own local port, which a request through the ingress
            // can't change, unlike its Host header.
            app.UseHealthChecks(ReadinessPath, port);
            app.UseHealthChecks(LivenessPath, port, new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
            next(app);
        };
    }
}
