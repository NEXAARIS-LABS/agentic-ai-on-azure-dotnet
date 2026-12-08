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
