using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Aspire.Hosting.Testing;

namespace AgenticAi.DataTests;

/// <summary>
/// The data chain has no authentication until stage 5, so nothing in it may be reachable from another computer. Each
/// endpoint must accept a connection on loopback and refuse one on this computer's own network address.
/// </summary>
[Collection<DataChain>]
public partial class LocalOnlyTests(DataApp data)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("mcp", "http")]
    [InlineData("dab", "http")]
    [InlineData("sql", "tcp")]
    public async Task Listens_on_loopback_only(string resource, string endpoint)
    {
        var port = data.App.GetEndpoint(resource, endpoint).Port;
        var external = NetworkAddress();
        Assert.SkipWhen(external is null, "This computer has no network address other than loopback.");

        Assert.Null(await ConnectAsync(IPAddress.Loopback, port));
        var error = await ConnectAsync(external!, port);
        Assert.True(
            error is SocketError.ConnectionRefused,
            $"{resource} on port {port} answered on {external}, or the attempt failed in another way: {error?.ToString() ?? "connected"}.");
    }

    [Fact]
    public async Task Publishes_container_ports_on_loopback_only()
    {
        // Skips the test, as the others do through App, when Docker isn't running.
        _ = data.App;
        var containers = await DataApp.RunDockerAsync("ps --format \"{{.Names}}\t{{.Ports}}\"");
        var published = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length == 2 && AppContainer().IsMatch(parts[0]))
            .SelectMany(parts => parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(mapping => mapping.Contains("->", StringComparison.Ordinal))
                .Select(mapping => (Container: parts[0], Mapping: mapping)))
            .ToList();

        Assert.NotEmpty(published);
        Assert.All(published, port => Assert.True(
            port.Mapping.StartsWith("127.0.0.1:", StringComparison.Ordinal) || port.Mapping.StartsWith("[::1]:", StringComparison.Ordinal),
            $"{port.Container} publishes {port.Mapping}."));
    }

    // Aspire names a container after its resource, with eight random letters.
    [GeneratedRegex("^(sql|dab)-[a-z]{8}$")]
    private static partial Regex AppContainer();

    private static IPAddress? NetworkAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus is OperationalStatus.Up
                && network.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .FirstOrDefault(address => address.AddressFamily is AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));

    // Null when the connection succeeded.
    private static async Task<SocketError?> ConnectAsync(IPAddress address, int port)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await socket.ConnectAsync(address, port, timeout.Token);
            return null;
        }
        catch (SocketException exception)
        {
            return exception.SocketErrorCode;
        }
        catch (OperationCanceledException) when (!Cancellation.IsCancellationRequested)
        {
            return SocketError.TimedOut;
        }
    }
}
