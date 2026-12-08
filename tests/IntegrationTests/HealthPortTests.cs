using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AgenticAi.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace AgenticAi.IntegrationTests;

/// <summary>
/// The health endpoints on a port of their own, as Container Apps' probes call them in Azure. A real Kestrel server,
/// because the port is the connection's local port, which an in-memory test server doesn't have.
/// </summary>
public class HealthPortTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Serves_health_only_on_the_health_port_and_before_sign_in(string environment)
    {
        var appPort = FreePort();
        var healthPort = FreePort();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration[ServiceDefaultsExtensions.HealthPortSetting] = healthPort.ToString(CultureInfo.InvariantCulture);
        builder.WebHost.UseUrls($"http://127.0.0.1:{appPort}", $"http://127.0.0.1:{healthPort}");
        builder.AddServiceDefaults();

        await using var app = builder.Build();
        // Stands in for a pipeline in which every other request needs sign-in.
        app.Use((HttpContext context, RequestDelegate _) =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        });
        app.MapDefaultEndpoints();
        await app.StartAsync(Cancellation);

        using var http = new HttpClient();
        using var health = await http.GetAsync(new Uri($"http://127.0.0.1:{healthPort}/health"), Cancellation);
        using var alive = await http.GetAsync(new Uri($"http://127.0.0.1:{healthPort}/alive"), Cancellation);
        using var otherPath = await http.GetAsync(new Uri($"http://127.0.0.1:{healthPort}/chat"), Cancellation);
        using var appHealth = await http.GetAsync(new Uri($"http://127.0.0.1:{appPort}/health"), Cancellation);
        using var spoofed = new HttpRequestMessage(HttpMethod.Get, new Uri($"http://127.0.0.1:{appPort}/health"));
        spoofed.Headers.Host = $"127.0.0.1:{healthPort}";
        using var spoofedHost = await http.SendAsync(spoofed, Cancellation);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, otherPath.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, appHealth.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, spoofedHost.StatusCode);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
