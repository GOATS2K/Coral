using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Coral.Desktop.Services;

/// <summary>
/// Whether a server runs on this computer. Its music is already on this disk, so it offers no downloads. On this
/// computer: localhost and loopback addresses, this machine's name, and any address of this machine's own network
/// interfaces (a LAN or Tailscale address that points back here).
/// </summary>
public static class LocalServer
{
    /// <summary>
    /// The snapshot harness signs in to a server on this Mac but draws the remote-server case; testers set
    /// CORAL_DESKTOP_ASSUME_REMOTE=1 to test Downloads against a server on the same machine.
    /// </summary>
    internal static bool AssumeRemote { get; set; } = Environment.GetEnvironmentVariable("CORAL_DESKTOP_ASSUME_REMOTE") == "1";

    /// <summary>Answers from the URL alone; a host name other than localhost or this machine's needs <see cref="IsLocalAsync"/>.</summary>
    public static bool IsLocal(Uri server, IReadOnlyCollection<IPAddress>? own = null)
    {
        // The library on this computer (the built-in server, or a Coral server on the same data folder).
        if (ThisComputer.IsBase(server)) return true;
        if (AssumeRemote) return false;
        var host = server.IdnHost.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            return true;
        if (IsMachineName(host)) return true;
        return IPAddress.TryParse(host, out var ip) && IsOwn(ip, own ?? OwnAddresses());
    }

    /// <summary>Also resolves other host names (a LAN name or a Tailscale MagicDNS name for this machine).</summary>
    public static async Task<bool> IsLocalAsync(Uri server, CancellationToken ct = default)
    {
        if (ThisComputer.IsBase(server)) return true;
        if (AssumeRemote) return false;
        if (IsLocal(server)) return true;
        if (IPAddress.TryParse(server.IdnHost.Trim('[', ']'), out _)) return false;
        try
        {
            var own = OwnAddresses();
            var addresses = await Dns.GetHostAddressesAsync(server.IdnHost, ct);
            return addresses.Length > 0 && addresses.All(a => IsOwn(a, own));
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            Console.Error.WriteLine($"[Coral] is {server.IdnHost} this computer: {e.Message}");
            return false;
        }
    }

    private static bool IsMachineName(string host)
    {
        var machine = Environment.MachineName;
        var first = host.Split('.')[0];
        return machine.Length > 0 && first.Equals(machine, StringComparison.OrdinalIgnoreCase)
            && (host.IndexOf('.') < 0 || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsOwn(IPAddress ip, IReadOnlyCollection<IPAddress> own)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return IPAddress.IsLoopback(ip) || own.Contains(ip);
    }

    public static IReadOnlyCollection<IPAddress> OwnAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address.IsIPv4MappedToIPv6 ? a.Address.MapToIPv4() : a.Address)
                .ToHashSet();
        }
        catch (NetworkInformationException e)
        {
            Console.Error.WriteLine($"[Coral] this computer's addresses: {e.Message}");
            return [];
        }
    }
}
