using System.Net;
using Coral.Services.Helpers;
using Xunit;

namespace Coral.Services.Tests;

public class LocalNetworkTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.1.20")]
    [InlineData("169.254.10.10")]
    [InlineData("100.64.0.1")]           // Tailscale
    [InlineData("100.127.255.254")]      // Tailscale, top of 100.64/10
    [InlineData("fd7a:115c:a1e0::1")]    // Tailscale IPv6
    [InlineData("fe80::1")]
    [InlineData("::ffff:192.168.1.20")]  // IPv4 on a dual-stack socket
    public void IsLocal_LocalAddresses(string address)
    {
        Assert.True(LocalNetwork.IsLocal(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]           // just above 172.16/12
    [InlineData("192.169.0.1")]
    [InlineData("100.128.0.1")]          // just above 100.64/10
    [InlineData("100.63.255.255")]       // just below
    [InlineData("2001:4860:4860::8888")]
    [InlineData("::ffff:8.8.8.8")]
    public void IsLocal_PublicAddresses(string address)
    {
        Assert.False(LocalNetwork.IsLocal(IPAddress.Parse(address)));
    }

    [Fact]
    public void IsLocal_NoAddress_IsNotLocal()
    {
        Assert.False(LocalNetwork.IsLocal(null));
    }
}
