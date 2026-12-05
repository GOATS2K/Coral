using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

public class DeviceNameTests
{
    [Fact]
    public void MacUsesTheComputerName()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/sbin/scutil", "--get ComputerName") { RedirectStandardOutput = true })!;
        var expected = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        Assert.Equal(expected, CoralApi.DeviceName());
    }

    [Fact]
    public void NeverEmpty() => Assert.False(string.IsNullOrWhiteSpace(CoralApi.DeviceName()));
}
