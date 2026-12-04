using System.Net;

namespace Coral.Services.Helpers;

/// <summary>Whether a client connects from this machine or the local network, which may sign in without a password.</summary>
public static class LocalNetwork
{
    private record Range(IPAddress Network, int PrefixLength);

    private static readonly Range[] Ranges =
    [
        new(IPAddress.Parse("127.0.0.0"), 8),     // this machine
        new(IPAddress.Parse("10.0.0.0"), 8),      // private
        new(IPAddress.Parse("172.16.0.0"), 12),   // private
        new(IPAddress.Parse("192.168.0.0"), 16),  // private
        new(IPAddress.Parse("169.254.0.0"), 16),  // link-local
        new(IPAddress.Parse("100.64.0.0"), 10),   // Tailscale (shared address space)
        new(IPAddress.IPv6Loopback, 128),         // this machine
        new(IPAddress.Parse("fe80::"), 10),       // link-local
        new(IPAddress.Parse("fc00::"), 7),        // unique local, Tailscale's fd7a:115c:a1e0::/48 included
    ];

    /// <summary>
    /// True for loopback, private, link-local and Tailscale addresses. Uses the connection's own address: forwarded
    /// headers are never trusted, so behind a reverse proxy every client counts as the proxy.
    /// </summary>
    public static bool IsLocal(IPAddress? address)
    {
        if (address == null)
            return false;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return Ranges.Any(range => Contains(range, address));
    }

    private static bool Contains(Range range, IPAddress address)
    {
        if (range.Network.AddressFamily != address.AddressFamily)
            return false;

        var network = range.Network.GetAddressBytes();
        var bytes = address.GetAddressBytes();
        var fullBytes = range.PrefixLength / 8;
        for (var i = 0; i < fullBytes; i++)
        {
            if (network[i] != bytes[i])
                return false;
        }

        var remainingBits = range.PrefixLength % 8;
        if (remainingBits == 0)
            return true;
        var mask = (byte)(0xFF << (8 - remainingBits));
        return (network[fullBytes] & mask) == (bytes[fullBytes] & mask);
    }
}
