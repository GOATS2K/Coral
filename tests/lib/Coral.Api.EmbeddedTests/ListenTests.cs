using System.Net;
using System.Net.Sockets;
using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>
/// The real standalone server with no --urls and no ASPNETCORE_URLS: Listen in config.json says where it answers, its
/// start lines say where to open it, and an address it can't use stops it with plain lines.
/// </summary>
[Collection(nameof(Embedded))]
public class ListenTests
{
    /// <summary>No address from the host: the box's .NET image sets ASPNETCORE_HTTP_PORTS, which would win.</summary>
    private static Dictionary<string, string?> Listen(string address, int port) => new()
    {
        ["ASPNETCORE_URLS"] = null,
        ["ASPNETCORE_HTTP_PORTS"] = null,
        ["ASPNETCORE_HTTPS_PORTS"] = null,
        ["DOTNET_URLS"] = null,
        ["CORAL_Listen__Address"] = address,
        ["CORAL_Listen__Port"] = port.ToString(),
    };

    [Fact]
    public async Task Network_AnswersOnThisComputersOwnAddress()
    {
        var port = FreePort();
        await using var server = await StandaloneServer.Start(TestFolders.New("listen-network"), Listen("0.0.0.0", port));
        var lines = await StartLines(server);

        Assert.Contains($"Open Coral on this computer: http://localhost:{port}", lines);
        Assert.Equal(200, await Status($"http://localhost:{port}"));

        var own = Coral.Api.StartLines.OwnAddresses();
        Assert.Equal(
            own.Take(4).Select(a => a.Tailscale
                ? $"Open Coral on devices with Tailscale: http://{a.Address}:{port}"
                : $"Open Coral on other devices: http://{a.Address}:{port}"),
            lines.Where(l => l.StartsWith("Open Coral on other devices") || l.StartsWith("Open Coral on devices with")));
        foreach (var address in own.Take(4))
            Assert.Equal(200, await Status($"http://{address.Address}:{port}"));
        await server.Stop();
    }

    [Fact]
    public async Task Network_GivesNoConnectionOnOtherIPv6Addresses()
    {
        // Only IPv4 and ::1 listen. A connection to another IPv6 address of this computer is refused by the system,
        // so a phone that tried a global IPv6 address goes on to IPv4. A machine without IPv6 has nothing to check.
        var port = FreePort();
        await using var server = await StandaloneServer.Start(TestFolders.New("listen-ipv6"), Listen("0.0.0.0", port));
        await StartLines(server);

        var ipv6 = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(u => u.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetworkV6 && !IPAddress.IsLoopback(a))
            .ToList();
        // The address of a VPN tunnel, or of AirDrop on a Mac, drops every connection instead of refusing it.
        Assert.All(await Task.WhenAll(ipv6.Select(Connect)), result => Assert.True(result is SocketError.ConnectionRefused or SocketError.TimedOut, $"{result}"));

        if (Socket.OSSupportsIPv6 && ipv6.Count > 0)
            Assert.Equal(200, await Status($"http://[::1]:{port}"));
        await server.Stop();

        async Task<SocketError> Connect(IPAddress address)
        {
            using var client = new TcpClient(AddressFamily.InterNetworkV6);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await client.ConnectAsync(address, port, timeout.Token);
                return SocketError.Success;
            }
            catch (SocketException e)
            {
                return e.SocketErrorCode;
            }
            catch (OperationCanceledException)
            {
                return SocketError.TimedOut;
            }
        }
    }

    [Fact]
    public async Task ThisComputer_AnswersOnlyOnLocalhost()
    {
        var port = FreePort();
        await using var server = await StandaloneServer.Start(TestFolders.New("listen-local"), Listen("127.0.0.1", port));
        var lines = await StartLines(server);

        Assert.Contains("Coral answers only on this computer.", lines);
        Assert.Contains("To open it on other devices, set Address to \"0.0.0.0\" under Listen in config.json.", lines);
        Assert.Equal(200, await Status($"http://localhost:{port}"));
        foreach (var address in Coral.Api.StartLines.OwnAddresses())
            Assert.Null(await Status($"http://{address.Address}:{port}"));
        await server.Stop();
    }

    [Fact]
    public async Task PortInUse_StopsWithTwoLines()
    {
        using var taken = new TcpListener(IPAddress.Any, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;

        await using var server = StandaloneServer.Launch(TestFolders.New("listen-busy"), Listen("0.0.0.0", port));

        Assert.Equal(1, await server.Exited(TimeSpan.FromMinutes(1)));
        Assert.Contains($"Port {port} is in use by another program.", server.Lines);
        Assert.Contains("Close that program or change Port under Listen in config.json.", server.Lines);
        Assert.DoesNotContain(server.Lines, l => l.TrimStart().StartsWith("at ") || l.Contains("Unhandled exception"));
    }

    [Fact]
    public async Task AddressThisComputerDoesNotHave_StopsWithTwoLines()
    {
        // 203.0.113.0/24 is for documentation (RFC 5737): no computer has it
        await using var server = StandaloneServer.Launch(TestFolders.New("listen-missing"), Listen("203.0.113.7", FreePort()));

        Assert.Equal(1, await server.Exited(TimeSpan.FromMinutes(1)));
        Assert.Contains("Coral can't use the address 203.0.113.7. This computer doesn't have it.", server.Lines);
        Assert.Contains("Change Address under Listen in config.json.", server.Lines);
        Assert.DoesNotContain(server.Lines, l => l.TrimStart().StartsWith("at ") || l.Contains("Unhandled exception"));
    }

    [Fact]
    public async Task Typo_StopsWithOneLine()
    {
        await using var server = StandaloneServer.Launch(TestFolders.New("listen-typo"), Listen("everywhere", FreePort()));

        Assert.Equal(1, await server.Exited(TimeSpan.FromMinutes(1)));
        Assert.Contains(
            "Address under Listen in config.json must be an IP address: \"0.0.0.0\" for every network, \"127.0.0.1\" for this computer only, or one address of this computer.",
            server.Lines);
    }

    /// <summary>The lines come right after Kestrel starts, a moment after coral.server.json.</summary>
    private static async Task<IReadOnlyList<string>> StartLines(StandaloneServer server)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!server.Lines.Any(l => l.StartsWith("Open Coral on this computer")))
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No start lines:\n{server.Output}");
            await Task.Delay(100);
        }

        await Task.Delay(200);
        return server.Lines;
    }

    /// <summary>The status code of GET /api/auth/status, or null when nothing answers.</summary>
    private static async Task<int?> Status(string server)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            return (int)(await http.GetAsync($"{server}/api/auth/status")).StatusCode;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
