using System.Net;
using System.Net.Sockets;
using Coral.Configuration.Models;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

public class ListenAddressTests
{
    private static IConfiguration Host(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private static ListenSettings Listen(string address, int port = 5000) => new() { Address = address, Port = port };

    [Theory]
    [InlineData("Network", ListenKind.Network)]
    [InlineData("network", ListenKind.Network)]
    [InlineData("ThisComputer", ListenKind.ThisComputer)]
    [InlineData(" thiscomputer ", ListenKind.ThisComputer)]
    [InlineData("192.168.1.20", ListenKind.OneAddress)]
    [InlineData("fd7a:115c:a1e0::1", ListenKind.OneAddress)]
    public void Decide_FromConfig(string address, ListenKind kind)
    {
        var listen = ListenAddress.Decide(Host(), Listen(address, 5123));

        Assert.Equal(kind, listen.Kind);
        Assert.Equal(5123, listen.Port);
        Assert.Equal(kind == ListenKind.OneAddress ? IPAddress.Parse(address) : null, listen.Address);
    }

    [Fact]
    public void Decide_NewConfig_IsTheNetworkOnPort5000()
    {
        var listen = ListenAddress.Decide(Host(), new ServerConfiguration().Listen);

        Assert.Equal(new ListenAddress(ListenKind.Network, 5000), listen);
    }

    [Theory]
    [InlineData("urls", "http://+:5000")]
    [InlineData("http_ports", "8080")]
    [InlineData("https_ports", "8443")]
    [InlineData("Kestrel:Endpoints:Http:Url", "http://localhost:5001")]
    public void Decide_HostSettingsWin(string key, string value)
    {
        var listen = ListenAddress.Decide(Host((key, value)), Listen("ThisComputer"));

        Assert.Equal(ListenKind.FromHost, listen.Kind);
    }

    [Fact]
    public void Decide_OneUrl_KnowsItsAddressAndPort()
    {
        var listen = ListenAddress.Decide(Host(("urls", "http://10.9.9.9:5050")), Listen("Network"));

        Assert.Equal(new ListenAddress(ListenKind.FromHost, 5050, IPAddress.Parse("10.9.9.9")), listen);
    }

    [Theory]
    [InlineData("everywhere")]
    [InlineData("")]
    [InlineData("localhost:5000")]
    [InlineData("5000")]
    public void Decide_Typo_SaysWhatAddressTakes(string address)
    {
        var error = Assert.Throws<ListenException>(() => ListenAddress.Decide(Host(), Listen(address)));

        Assert.Equal(
            ["Address under Listen in config.json must be \"Network\", \"ThisComputer\" or an IP address of this computer."],
            error.Lines);
    }

    [Fact]
    public void BindErrorLines_PortInUse()
    {
        var listen = new ListenAddress(ListenKind.Network, 5000);
        var kestrel = new IOException("Failed to bind to address http://[::]:5000: address already in use.",
            new AddressInUseException("Address already in use", new SocketException((int)SocketError.AddressAlreadyInUse)));

        Assert.Equal(
            ["Port 5000 is in use by another program.", "Close that program or change Port under Listen in config.json."],
            listen.BindErrorLines(kestrel)!);
    }

    [Fact]
    public void BindErrorLines_AddressThisComputerDoesNotHave()
    {
        var listen = new ListenAddress(ListenKind.OneAddress, 5000, IPAddress.Parse("10.9.9.9"));

        Assert.Equal(
            ["Coral can't use the address 10.9.9.9. This computer doesn't have it.", "Change Address under Listen in config.json."],
            listen.BindErrorLines(new SocketException((int)SocketError.AddressNotAvailable))!);
    }

    [Fact]
    public void BindErrorLines_PortBelow1024()
    {
        var listen = new ListenAddress(ListenKind.ThisComputer, 80);

        Assert.Equal(
            ["Coral can't use the port 80. Pick a port from 1024 up.", "Change Port under Listen in config.json."],
            listen.BindErrorLines(new SocketException((int)SocketError.AccessDenied), windows: false)!);
    }

    [Fact]
    public void BindErrorLines_AccessDeniedOnWindows_IsAPortInUse()
    {
        // WSAEACCES: a reserved port range (Hyper-V, WSL) or a port another program holds for itself
        var listen = new ListenAddress(ListenKind.Network, 5000);

        Assert.Equal(
            ["Port 5000 is in use by another program.", "Close that program or change Port under Listen in config.json."],
            listen.BindErrorLines(new SocketException((int)SocketError.AccessDenied), windows: true)!);
    }

    [Fact]
    public void BindErrorLines_FromHost_PointsAtUrls()
    {
        var listen = new ListenAddress(ListenKind.FromHost, 0);

        Assert.Equal(
            ["Coral can't use this address. This computer doesn't have it.", "Check --urls or ASPNETCORE_URLS."],
            listen.BindErrorLines(new SocketException((int)SocketError.AddressNotAvailable))!);
    }

    [Fact]
    public void BindErrorLines_FromUrls_NeverNamesConfigJson()
    {
        var listen = new ListenAddress(ListenKind.FromHost, 5000, IPAddress.Parse("10.9.9.9"));

        foreach (var error in new[] { SocketError.AddressAlreadyInUse, SocketError.AddressNotAvailable, SocketError.AccessDenied })
        {
            var lines = listen.BindErrorLines(new SocketException((int)error), windows: false)!;
            Assert.Equal("Check --urls or ASPNETCORE_URLS.", lines[1]);
            Assert.DoesNotContain(lines, l => l.Contains("config.json"));
        }
    }

    [Fact]
    public void BindErrorLines_OtherError_IsNull()
    {
        var listen = new ListenAddress(ListenKind.Network, 5000);

        Assert.Null(listen.BindErrorLines(new InvalidOperationException("something else")));
    }

    [Fact]
    public void CheckBeforeStart_PortInUse_NamesThePort()
    {
        using var taken = new TcpListener(IPAddress.Any, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;

        var lines = new ListenAddress(ListenKind.Network, port).CheckBeforeStart(Host());

        Assert.Equal(
            [$"Port {port} is in use by another program.", "Close that program or change Port under Listen in config.json."],
            lines!);
    }

    [Fact]
    public void CheckBeforeStart_UrlsWithAnAddressThisComputerDoesNotHave()
    {
        var host = Host(("urls", "http://127.0.0.1:0;http://203.0.113.7:5000"));

        var lines = ListenAddress.Decide(host, Listen("Network")).CheckBeforeStart(host);

        Assert.Equal(
            ["Coral can't use the address 203.0.113.7. This computer doesn't have it.", "Check --urls or ASPNETCORE_URLS."],
            lines!);
    }

    [Fact]
    public void CheckBeforeStart_FreePort_IsNull()
    {
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }

        Assert.Null(new ListenAddress(ListenKind.ThisComputer, port).CheckBeforeStart(Host()));
        Assert.Null(new ListenAddress(ListenKind.Network, port).CheckBeforeStart(Host()));
    }

    [Theory]
    [InlineData("192.168.1.30", true)]
    [InlineData("100.101.102.103", true)]
    [InlineData("::ffff:10.0.0.5", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("203.0.113.7", false)]
    [InlineData("2001:db8::1", false)]
    public async Task LocalNetworkOnly_LetsOnlyLocalDevicesIn(string remote, bool served)
    {
        var logger = Substitute.For<ILogger>();
        var filter = new LocalNetworkOnly(5000, logger);
        var reached = false;
        var middleware = filter.Middleware(_ =>
        {
            reached = true;
            return Task.CompletedTask;
        });

        await middleware(Connection(remote));

        Assert.Equal(served, reached);
    }

    [Fact]
    public async Task LocalNetworkOnly_LogsTheFirstRefusalOnce()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var middleware = new LocalNetworkOnly(5000, logger).Middleware(_ => Task.CompletedTask);

        await middleware(Connection("203.0.113.7"));
        await middleware(Connection("198.51.100.1"));

        var logged = logger.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ILogger.Log)).ToList();
        var message = Assert.Single(logged).GetArguments()[2]!.ToString();
        Assert.Equal("Coral refused a connection from 203.0.113.7. It is outside your local network. " +
                     "To allow connections from any address, start Coral with --urls \"http://*:5000\".", message);
    }

    private static ConnectionContext Connection(string remote)
    {
        var connection = new Microsoft.AspNetCore.Connections.DefaultConnectionContext();
        connection.RemoteEndPoint = new IPEndPoint(IPAddress.Parse(remote), 50000);
        return connection;
    }
}

public class StartLinesTests
{
    private static readonly OwnAddress[] Own =
        [new(IPAddress.Parse("192.168.1.20"), Tailscale: false), new(IPAddress.Parse("100.64.1.2"), Tailscale: true)];

    [Theory]
    [InlineData("http://[::]:5000")]
    [InlineData("http://0.0.0.0:5000")]
    [InlineData("http://+:5000")]
    [InlineData("http://*:5000")]
    public void Network_ListsThisComputerAndEveryAddress(string address)
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5000",
            "Open Coral on other devices: http://192.168.1.20:5000",
            "Open Coral on devices with Tailscale: http://100.64.1.2:5000",
        ], StartLines.For([address], Own, inCoralImage: false, fromConfig: true));
    }

    [Fact]
    public void Network_AsKestrelGivesIt_IPv4AndLocalhost()
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5000",
            "Open Coral on other devices: http://192.168.1.20:5000",
            "Open Coral on devices with Tailscale: http://100.64.1.2:5000",
        ], StartLines.For(["http://0.0.0.0:5000", "http://[::1]:5000"], Own, inCoralImage: false, fromConfig: true));
    }

    [Theory]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.101.102.103", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("100.63.0.1", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("192.168.1.20", false)]
    public void IsTailscale(string address, bool tailscale) =>
        Assert.Equal(tailscale, StartLines.IsTailscale(IPAddress.Parse(address)));

    [Fact]
    public void Network_AtMostFourAddresses()
    {
        var own = Enumerable.Range(1, 6).Select(i => new OwnAddress(IPAddress.Parse($"10.0.0.{i}"), false)).ToList();

        var lines = StartLines.For(["http://[::]:5000"], own, inCoralImage: false, fromConfig: true);

        Assert.Equal(5, lines.Count);
    }

    [Fact]
    public void Network_NoAddress_SaysToConnect()
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5000",
            "This computer has no network address. Connect it to a network and start Coral again.",
        ], StartLines.For(["http://[::]:5000"], [], inCoralImage: false, fromConfig: true));
    }

    [Fact]
    public void CoralImage_PointsAtTheHostsAddress()
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5000",
            "Open Coral on other devices with this computer's address and port 5000.",
        ], StartLines.For(["http://[::]:5000"], Own, inCoralImage: true, fromConfig: false));
    }

    [Theory]
    [InlineData("http://localhost:5000")]
    [InlineData("http://127.0.0.1:5000")]
    [InlineData("http://[::1]:5000")]
    public void ThisComputer_SaysHowToChangeIt(string address)
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5000",
            "Coral answers only on this computer.",
            "To open it on other devices, set Address to \"Network\" under Listen in config.json.",
        ], StartLines.For([address, "http://[::1]:5000"], Own, inCoralImage: false, fromConfig: true));
    }

    [Fact]
    public void ThisComputerFromUrls_HasNoConfigHint()
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5031",
            "Coral answers only on this computer.",
        ], StartLines.For(["http://127.0.0.1:5031"], Own, inCoralImage: false, fromConfig: false));
    }

    [Fact]
    public void OneAddress_SaysItIsTheOnlyOne()
    {
        Assert.Equal(["Coral answers only at http://192.168.1.20:5000."],
            StartLines.For(["http://192.168.1.20:5000"], Own, inCoralImage: false, fromConfig: true));
    }

    [Fact]
    public void LocalhostAndOneAddress_ListsBoth()
    {
        Assert.Equal(
        [
            "Open Coral on this computer: http://localhost:5000",
            "Open Coral on other devices: http://192.168.1.20:5000",
        ], StartLines.For(["http://localhost:5000", "http://192.168.1.20:5000"], Own, inCoralImage: false, fromConfig: false));
    }

    [Theory]
    [InlineData(new[] { "http://[::]:5000" }, 5000)]
    [InlineData(new[] { "http://localhost:5001", "http://192.168.1.20:5002" }, 5002)]
    [InlineData(new[] { "http://localhost:5001", "http://127.0.0.1:5001" }, null)]
    public void NetworkPort(string[] addresses, int? port) => Assert.Equal(port, StartLines.NetworkPort(addresses));
}

public class WindowsFirewallTests
{
    private const string Program = @"C:\Users\sam\Downloads\coral\Coral.Api.exe";

    [Fact]
    public void BlockRule_GivesTheCommandWithThePathAndPort()
    {
        Assert.Equal(
        [
            "Windows Firewall blocks Coral. Other devices can't open it.",
            "To allow Coral, run this in PowerShell as administrator:",
            @"Get-NetFirewallApplicationFilter -Program 'C:\Users\sam\Downloads\coral\Coral.Api.exe' | Get-NetFirewallRule | Where-Object Action -eq Block | Remove-NetFirewallRule; " +
            @"New-NetFirewallRule -DisplayName ""Coral"" -Direction Inbound -Action Allow -Protocol TCP -LocalPort 5123 -Program 'C:\Users\sam\Downloads\coral\Coral.Api.exe' -Profile Private",
        ], WindowsFirewall.Lines(new FirewallState(BlocksProgram: true, PublicNetwork: true), Program, 5123));
    }

    [Fact]
    public void AllowCommand_QuotesAnApostrophe()
    {
        Assert.Contains("'C:\\Bob''s\\Coral.Api.exe'", WindowsFirewall.AllowCommand(@"C:\Bob's\Coral.Api.exe", 5000));
    }

    [Fact]
    public void PublicNetwork_SaysToSetItToPrivate()
    {
        Assert.Equal(
        [
            "This network is set to Public. Other devices may not be able to open Coral.",
            "Set the network to Private in Windows Settings › Network & internet.",
        ], WindowsFirewall.Lines(new FirewallState(BlocksProgram: false, PublicNetwork: true), Program, 5000));
    }

    [Fact]
    public void NothingInTheWay_SaysNothing()
    {
        Assert.Empty(WindowsFirewall.Lines(new FirewallState(BlocksProgram: false, PublicNetwork: false), Program, 5000));
    }
}
