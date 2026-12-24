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

    /// <summary>True for loopback, private, link-local and Tailscale addresses.</summary>
    public static bool IsLocal(IPAddress? address)
    {
        if (address == null)
            return false;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return Ranges.Any(range => Contains(range, address));
    }

    /// <summary>
    /// Whether the client behind a connection is local. A reverse proxy on this machine makes every client look local,
    /// so every address it forwards must be local too. A client that forges the headers can only shut itself out.
    /// </summary>
    /// <param name="connection">The connection's own address.</param>
    /// <param name="forwardedFor">The values of the request's <see cref="ForwardedForHeaders"/>.</param>
    public static bool IsLocalClient(IPAddress? connection, IEnumerable<string?> forwardedFor) =>
        IsLocal(connection)
        && forwardedFor
            .SelectMany(header => (header ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .All(IsLocalAddress);

    /// <summary>The headers in which proxies name the client they forward.</summary>
    public static readonly string[] ForwardedForHeaders = ["X-Forwarded-For", "X-Real-IP"];

    // Some proxies add the port: "192.168.1.20:51000" or "[fd00::1]:51000"
    private static bool IsLocalAddress(string value) =>
        (IPAddress.TryParse(value, out var address) && IsLocal(address))
        || (IPEndPoint.TryParse(value, out var endpoint) && IsLocal(endpoint.Address));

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
