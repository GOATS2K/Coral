using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Coral.Configuration.Models;
using Coral.Services.Helpers;
using Microsoft.AspNetCore.Connections;

namespace Coral.Api;

public enum ListenKind
{
    /// <summary>--urls, ASPNETCORE_URLS, ASPNETCORE_HTTP_PORTS or Kestrel:Endpoints chose the addresses.</summary>
    FromHost,
    Network,
    ThisComputer,
    OneAddress,
}

/// <summary>Where the standalone server listens: from the host's settings, or from Listen in config.json.</summary>
public record ListenAddress(ListenKind Kind, int Port, IPAddress? Address = null)
{
    /// <summary>Decides it. The host's settings win over config.json, so Docker and the dev launch profile stay as they are.</summary>
    /// <exception cref="ListenException">Listen's Address is none of its forms.</exception>
    public static ListenAddress Decide(IConfiguration host, ListenSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(host["urls"])
            || !string.IsNullOrWhiteSpace(host["http_ports"])
            || !string.IsNullOrWhiteSpace(host["https_ports"])
            || host.GetSection("Kestrel:Endpoints").GetChildren().Any())
            return FromHost(host["urls"]);

        var address = settings.Address.Trim();
        if (address.Equals(ListenSettings.Network, StringComparison.OrdinalIgnoreCase))
            return new ListenAddress(ListenKind.Network, settings.Port);
        if (address.Equals(ListenSettings.ThisComputer, StringComparison.OrdinalIgnoreCase))
            return new ListenAddress(ListenKind.ThisComputer, settings.Port);
        // IPAddress also reads "5000" as an address (0.0.19.136): an address here has its dots or colons
        if ((address.Contains('.') || address.Contains(':')) && IPAddress.TryParse(address, out var ip))
            return new ListenAddress(ListenKind.OneAddress, settings.Port, ip);
        throw new ListenException(
            "Address under Listen in config.json must be \"Network\", \"ThisComputer\" or an IP address of this computer.");
    }

    /// <summary>
    /// The host chose the addresses. With one address in --urls or ASPNETCORE_URLS, its port and IP address are known
    /// for the error lines; else they stay unknown (0 and null).
    /// </summary>
    private static ListenAddress FromHost(string? urls)
    {
        var all = (urls ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (all.Length != 1 || !StartLines.TryParse(all[0], out var uri, out var host))
            return new ListenAddress(ListenKind.FromHost, 0);
        var ip = IPAddress.TryParse(host, out var parsed) && !parsed.Equals(IPAddress.Any) && !parsed.Equals(IPAddress.IPv6Any)
            ? parsed
            : null;
        return new ListenAddress(ListenKind.FromHost, uri.Port, ip);
    }

    /// <summary>Points Kestrel at the address. With the host's own settings it changes nothing.</summary>
    public void Configure(Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions kestrel)
    {
        switch (Kind)
        {
            case ListenKind.Network:
                var filter = new LocalNetworkOnly(Port, kestrel.ApplicationServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger<LocalNetworkOnly>());
                // Every IPv4 address, and localhost on IPv6. A device that finds this computer by a global IPv6 address
                // (a phone and name.local) gets no connection there and tries IPv4, so it is never let in and refused.
                kestrel.Listen(IPAddress.Any, Port, listen => listen.Use(filter.Middleware));
                if (HasIPv6Loopback())
                    kestrel.Listen(IPAddress.IPv6Loopback, Port);
                break;
            case ListenKind.ThisComputer:
                kestrel.ListenLocalhost(Port);
                break;
            case ListenKind.OneAddress:
                kestrel.Listen(Address!, Port);
                break;
        }
    }

    /// <summary>
    /// Binds each address for a moment, the way Kestrel will, and gives the lines for the first one that fails, or null
    /// when all work. It runs before the workers start, so a wrong address stops Coral before it downloads or scans.
    /// </summary>
    public string[]? CheckBeforeStart(IConfiguration host)
    {
        foreach (var endpoint in Endpoints(host))
        {
            var error = TryBind(endpoint);
            if (error == null)
                continue;
            var failed = this with
            {
                Port = endpoint.Port,
                Address = endpoint.Address.Equals(IPAddress.IPv6Any) || endpoint.Address.Equals(IPAddress.Any) ? null : endpoint.Address,
            };
            return failed.BindErrorLines(error);
        }

        return null;
    }

    private IEnumerable<IPEndPoint> Endpoints(IConfiguration host)
    {
        switch (Kind)
        {
            case ListenKind.Network:
                yield return new IPEndPoint(IPAddress.Any, Port);
                if (HasIPv6Loopback())
                    yield return new IPEndPoint(IPAddress.IPv6Loopback, Port);
                break;
            case ListenKind.ThisComputer:
                yield return new IPEndPoint(IPAddress.Loopback, Port);
                break;
            case ListenKind.OneAddress:
                yield return new IPEndPoint(Address!, Port);
                break;
            case ListenKind.FromHost:
                var urls = (host["urls"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (urls.Length > 0)
                {
                    foreach (var url in urls)
                    {
                        if (!StartLines.TryParse(url, out var uri, out var name) || uri.Port == 0)
                            continue;
                        // Kestrel listens on every address for a host name other than localhost
                        yield return new IPEndPoint(
                            name == "localhost" ? IPAddress.Loopback
                            : IPAddress.TryParse(name, out var ip) ? ip
                            : IPAddress.IPv6Any, uri.Port);
                    }
                }
                else
                {
                    foreach (var port in (host["http_ports"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (int.TryParse(port, out var number) && number > 0)
                            yield return new IPEndPoint(IPAddress.IPv6Any, number);
                    }
                }

                break;
        }
    }

    /// <summary>Whether this computer has ::1. A system with IPv6 turned off has none.</summary>
    private static bool HasIPv6Loopback() => Socket.OSSupportsIPv6 && TryBind(new IPEndPoint(IPAddress.IPv6Loopback, 0)) == null;

    /// <summary>The error binding gives, or null. Like Kestrel, [::] falls back to 0.0.0.0 where IPv6 is off.</summary>
    private static SocketException? TryBind(IPEndPoint endpoint)
    {
        try
        {
            using var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            if (endpoint.Address.Equals(IPAddress.IPv6Any))
                socket.DualMode = true;
            socket.Bind(endpoint);
            return null;
        }
        catch (SocketException e) when (endpoint.Address.Equals(IPAddress.IPv6Any)
                                        && e.SocketErrorCode is not (SocketError.AddressAlreadyInUse or SocketError.AccessDenied))
        {
            return TryBind(new IPEndPoint(IPAddress.Any, endpoint.Port));
        }
        catch (SocketException e)
        {
            return e;
        }
    }

    /// <summary>
    /// The plain lines for the error that stopped Kestrel from listening, or null when it is another error.
    /// </summary>
    public string[]? BindErrorLines(Exception error) => BindErrorLines(error, OperatingSystem.IsWindows());

    /// <param name="windows">
    /// On Windows, AccessDenied (WSAEACCES) means a reserved port range (Hyper-V, WSL, Docker Desktop) or a port another
    /// program holds for itself, never a port under 1024. It gets the lines of a port in use.
    /// </param>
    public string[]? BindErrorLines(Exception error, bool windows)
    {
        var socketError = SocketErrorOf(error);
        if (socketError == null)
            return null;
        if (windows && socketError == SocketError.AccessDenied)
            socketError = SocketError.AddressAlreadyInUse;

        var fix = Kind == ListenKind.FromHost ? "Check --urls or ASPNETCORE_URLS." : null;
        var port = Port > 0 ? Port.ToString() : null;
        return socketError switch
        {
            SocketError.AddressAlreadyInUse =>
            [
                port != null ? $"Port {port} is in use by another program." : "The port is in use by another program.",
                fix ?? "Close that program or change Port under Listen in config.json.",
            ],
            SocketError.AddressNotAvailable =>
            [
                Address != null
                    ? $"Coral can't use the address {Address}. This computer doesn't have it."
                    : "Coral can't use this address. This computer doesn't have it.",
                fix ?? "Change Address under Listen in config.json.",
            ],
            SocketError.AccessDenied =>
            [
                port != null ? $"Coral can't use the port {port}. Pick a port from 1024 up." : "Coral can't use this port. Pick a port from 1024 up.",
                fix ?? "Change Port under Listen in config.json.",
            ],
            _ => null,
        };
    }

    private static SocketError? SocketErrorOf(Exception error)
    {
        for (Exception? e = error; e != null; e = e.InnerException)
        {
            if (e is AddressInUseException)
                return SocketError.AddressAlreadyInUse;
            if (e is SocketException socket)
                return socket.SocketErrorCode;
        }

        return null;
    }
}

/// <summary>An address in Listen that Coral can't use. Its lines are for the console, without a stack trace.</summary>
public class ListenException(params string[] lines) : Exception(string.Join(" ", lines))
{
    public string[] Lines { get; } = lines;
}

/// <summary>
/// With Listen's Address "Network", only devices on a local network or Tailscale may connect (the same addresses
/// that may sign in without a password). Others are closed, and the first one is logged.
/// </summary>
public sealed class LocalNetworkOnly(int port, ILogger logger)
{
    private int _logged;

    public ConnectionDelegate Middleware(ConnectionDelegate next) => async connection =>
    {
        var remote = (connection.RemoteEndPoint as IPEndPoint)?.Address;
        if (LocalNetwork.IsLocal(remote))
        {
            await next(connection);
            return;
        }

        if (Interlocked.Exchange(ref _logged, 1) == 0)
            logger.LogWarning(
                "Coral refused a connection from {Address}. It is outside your local network. " +
                "To allow connections from any address, start Coral with --urls \"http://*:{Port}\".",
                remote?.IsIPv4MappedToIPv6 == true ? remote.MapToIPv4() : remote, port);
    };
}

/// <summary>An address of this computer that other devices can use. Tailscale's work only on devices with Tailscale.</summary>
public record OwnAddress(IPAddress Address, bool Tailscale);

/// <summary>The lines the standalone server prints once it listens: where to open it.</summary>
public static class StartLines
{
    private const int MostOtherAddresses = 4;

    /// <param name="addresses">Kestrel's real addresses (IServerAddressesFeature), like http://[::]:5000.</param>
    /// <param name="own">This computer's addresses on its networks (<see cref="OwnAddresses"/>).</param>
    /// <param name="inCoralImage">Coral's Docker image: its own addresses aren't the ones other devices use.</param>
    /// <param name="fromConfig">The addresses came from Listen in config.json, so its lines may name it.</param>
    public static List<string> For(IEnumerable<string> addresses, IReadOnlyList<OwnAddress> own, bool inCoralImage,
        bool fromConfig)
    {
        string? thisComputer = null;
        var others = new List<string>();
        var tailscale = new List<string>();
        var specific = new List<string>();
        int? networkPort = null;
        var scheme = "http";

        foreach (var text in addresses)
        {
            if (!TryParse(text, out var uri, out var host))
                continue;
            if (host is "+" or "*" || (IPAddress.TryParse(host, out var any) && (any.Equals(IPAddress.Any) || any.Equals(IPAddress.IPv6Any))))
            {
                networkPort ??= uri.Port;
                scheme = uri.Scheme;
                thisComputer ??= $"{uri.Scheme}://localhost:{uri.Port}";
            }
            else if (host == "localhost" || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)))
            {
                thisComputer ??= $"{uri.Scheme}://localhost:{uri.Port}";
            }
            else
            {
                specific.Add(uri.GetLeftPart(UriPartial.Authority));
            }
        }

        var lines = new List<string>();
        if (thisComputer == null && networkPort == null)
        {
            lines.AddRange(specific.Select(s => $"Coral answers only at {s}."));
            return lines;
        }

        if (thisComputer != null)
            lines.Add($"Open Coral on this computer: {thisComputer}");

        if (networkPort is { } port)
        {
            if (inCoralImage)
                lines.Add($"Open Coral on other devices with this computer's address and port {port}.");
            else
            {
                foreach (var address in own.Take(MostOtherAddresses))
                    (address.Tailscale ? tailscale : others).Add($"{scheme}://{Host(address.Address)}:{port}");
            }
        }

        others.AddRange(specific);
        lines.AddRange(others.Distinct().Select(o => $"Open Coral on other devices: {o}"));
        lines.AddRange(tailscale.Select(t => $"Open Coral on devices with Tailscale: {t}"));

        if (networkPort != null && !inCoralImage && others.Count == 0 && tailscale.Count == 0)
            lines.Add("This computer has no network address. Connect it to a network and start Coral again.");
        if (networkPort == null && specific.Count == 0)
        {
            lines.Add("Coral answers only on this computer.");
            if (fromConfig)
                lines.Add("To open it on other devices, set Address to \"Network\" under Listen in config.json.");
        }

        return lines;
    }

    /// <summary>The port Coral answers on for other devices: of an address on every network or one IP address.</summary>
    public static int? NetworkPort(IEnumerable<string> addresses)
    {
        foreach (var text in addresses)
        {
            if (TryParse(text, out var uri, out var host)
                && host != "localhost" && !(IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)))
                return uri.Port;
        }

        return null;
    }

    /// <summary>
    /// This computer's IPv4 addresses that other devices can use: on a private network adapter with a default gateway
    /// first (the home network), Tailscale's last. Adapters without a gateway are left out: Hyper-V, WSL, Docker and
    /// VirtualBox make them, and no other device reaches them.
    /// </summary>
    public static List<OwnAddress> OwnAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n =>
                {
                    var properties = n.GetIPProperties();
                    var gateway = properties.GatewayAddresses.Any(g =>
                        g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    return properties.UnicastAddresses.Select(u => new { u.Address, Gateway = gateway });
                })
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && LocalNetwork.IsLocal(a.Address)
                            && !IPAddress.IsLoopback(a.Address) && a.Address.GetAddressBytes() is not [169, 254, ..])
                .Select(a => new { Own = new OwnAddress(a.Address, IsTailscale(a.Address)), a.Gateway })
                .Where(a => a.Gateway || a.Own.Tailscale)
                .OrderBy(a => a.Own.Tailscale)
                .Select(a => a.Own)
                .Distinct()
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>Tailscale gives each device an address in 100.64.0.0/10.</summary>
    public static bool IsTailscale(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes() is [100, >= 64 and < 128, ..];

    private static string Host(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();

    /// <summary>Kestrel's addresses can have "+" or "*" as host, which Uri doesn't take.</summary>
    internal static bool TryParse(string text, out Uri uri, out string host)
    {
        var wildcard = text.Contains("://+") ? "+" : text.Contains("://*") ? "*" : null;
        var parsable = wildcard != null ? text.Replace($"://{wildcard}", "://0.0.0.0") : text;
        if (!Uri.TryCreate(parsable, UriKind.Absolute, out uri!))
        {
            host = "";
            return false;
        }

        host = wildcard ?? uri.Host.Trim('[', ']');
        return true;
    }
}
