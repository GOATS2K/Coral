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
            listen.BindErrorLines(new SocketException((int)SocketError.AccessDenied))!);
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
    private static readonly IPAddress[] Own = [IPAddress.Parse("192.168.1.20"), IPAddress.Parse("100.64.1.2")];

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
            "Open Coral on other devices: http://100.64.1.2:5000",
        ], StartLines.For([address], Own, inCoralImage: false, fromConfig: true));
    }

    [Fact]
    public void Network_AtMostFourAddresses()
    {
        var own = Enumerable.Range(1, 6).Select(i => IPAddress.Parse($"10.0.0.{i}")).ToList();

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

public class FirewallCheckTests
{
    private const string Program = @"C:\Users\sam\Downloads\coral\Coral.Api.exe";
    private const FirewallProfiles All = (FirewallProfiles)0x7FFFFFFF; // NET_FW_PROFILE2_ALL

    private static FirewallState State(FirewallProfiles current, params FirewallRule[] rules) =>
        new(current, FirewallProfiles.Domain | FirewallProfiles.Private | FirewallProfiles.Public, rules);

    private static FirewallRule Rule(bool allow, string? app = Program, int protocol = 6, string? ports = "*",
        FirewallProfiles profiles = FirewallProfiles.Private, bool enabled = true, bool inbound = true) =>
        new(app, protocol, ports, profiles, enabled, inbound, allow);

    [Fact]
    public void BlockRuleFromCancel_GivesTheCommand()
    {
        var lines = FirewallCheck.Lines(State(FirewallProfiles.Private,
            Rule(allow: false, protocol: 6), Rule(allow: false, protocol: 17), Rule(allow: true, app: null, ports: "5000")),
            Program, 5000);

        Assert.Equal(
        [
            "Windows Firewall blocks Coral. Other devices can't open it.",
            "To allow Coral, run this in PowerShell as administrator:",
            FirewallCheck.AllowCommand(Program, 5000),
        ], lines);
    }

    [Fact]
    public void AllowCommand_RemovesTheBlockRulesAndAllowsPrivateNetworks()
    {
        Assert.Equal(
            @"Get-NetFirewallApplicationFilter -Program 'C:\Users\sam\Downloads\coral\Coral.Api.exe' | Get-NetFirewallRule | Where-Object Action -eq Block | Remove-NetFirewallRule; " +
            @"New-NetFirewallRule -DisplayName ""Coral"" -Direction Inbound -Action Allow -Protocol TCP -LocalPort 5000 -Program 'C:\Users\sam\Downloads\coral\Coral.Api.exe' -Profile Private",
            FirewallCheck.AllowCommand(Program, 5000));
        Assert.Contains("'C:\\Bob''s\\Coral.Api.exe'", FirewallCheck.AllowCommand(@"C:\Bob's\Coral.Api.exe", 5000));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [InlineData("5000")]
    [InlineData("80,5000")]
    [InlineData("4000-6000")]
    public void AllowRule_SaysNothing(string ports)
    {
        Assert.Empty(FirewallCheck.Lines(State(FirewallProfiles.Private, Rule(allow: true, ports: ports)), Program, 5000));
    }

    [Fact]
    public void AllowRuleForThePortOnly_SaysNothing()
    {
        Assert.Empty(FirewallCheck.Lines(State(FirewallProfiles.Private, Rule(allow: true, app: null, ports: "5000")),
            Program, 5000));
    }

    [Fact]
    public void ProgramPathWithOtherCase_Matches()
    {
        Assert.Empty(FirewallCheck.Lines(State(FirewallProfiles.Private, Rule(allow: true, app: Program.ToUpperInvariant())),
            Program, 5000));
    }

    [Fact]
    public void NoRule_SaysWindowsMayAsk()
    {
        Assert.Equal(["Windows may ask if Coral can use the network. Pick \"Private networks\" and select Allow access."],
            FirewallCheck.Lines(State(FirewallProfiles.Private), Program, 5000));
    }

    [Fact]
    public void RulesThatDoNotApply_AreIgnored()
    {
        var lines = FirewallCheck.Lines(State(FirewallProfiles.Private,
                Rule(allow: false, profiles: FirewallProfiles.Public),
                Rule(allow: false, enabled: false),
                Rule(allow: false, inbound: false),
                Rule(allow: false, protocol: 17),
                Rule(allow: true, ports: "5001"),
                Rule(allow: true, app: @"C:\Other\app.exe")),
            Program, 5000);

        Assert.Equal(["Windows may ask if Coral can use the network. Pick \"Private networks\" and select Allow access."], lines);
    }

    [Fact]
    public void PublicNetwork_SaysToSetItToPrivate()
    {
        Assert.Equal(
        [
            "This network is set to Public. Other devices can't open Coral.",
            "Set the network to Private in Windows Settings › Network & internet.",
        ], FirewallCheck.Lines(State(FirewallProfiles.Public, Rule(allow: true)), Program, 5000));
    }

    [Fact]
    public void PublicNetworkWithAnAllowRuleForAll_SaysNothing()
    {
        Assert.Empty(FirewallCheck.Lines(State(FirewallProfiles.Public, Rule(allow: true, profiles: All)), Program, 5000));
    }

    [Fact]
    public void FirewallOff_SaysNothing()
    {
        var state = new FirewallState(FirewallProfiles.Private, FirewallProfiles.Public, [Rule(allow: false)]);

        Assert.Empty(FirewallCheck.Lines(state, Program, 5000));
    }
}
