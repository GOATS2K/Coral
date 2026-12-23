using Coral.Desktop.Services;
using Velopack.Locators;

namespace Coral.Desktop.Tests;

/// <summary>Coral starts again after it closes, with Velopack's program.</summary>
public class AppRestartTests
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "app-restart", Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void VelopacksProgramWaitsForThisProcessAndStartsCoral()
    {
        var program = Path.Combine(_dir, "Update.exe");
        File.WriteAllText(program, "");
        var started = new Started();
        Assert.True(AppRestart.StartAgainOnExit(new Locator(_dir, program, started)));
        Assert.Equal(program, started.Program);
        Assert.Equal(["start", "--waitPid", "4711"], started.Args);
    }

    [Fact]
    public void ACopyVelopackDidntInstallCantStartItselfAgain()
    {
        var started = new Started();
        Assert.False(AppRestart.StartAgainOnExit(new Locator(_dir, Path.Combine(_dir, "missing.exe"), started)));
        Assert.Null(started.Program);
        // No locator at all: Velopack didn't start (tests, a broken install).
        Assert.False(AppRestart.StartAgainOnExit());
    }

    private sealed class Locator(string dir, string program, IProcessImpl process)
        : TestVelopackLocator("CoralDesktop", "2.1.0", dir, dir, dir, program)
    {
        public override IProcessImpl Process => process;
    }

    private sealed class Started : IProcessImpl
    {
        public string? Program { get; private set; }
        public string[] Args { get; private set; } = [];
        public string GetCurrentProcessPath() => throw new NotSupportedException();
        public uint GetCurrentProcessId() => 4711;
        public void Exit(int exitCode) => throw new NotSupportedException();

        public void StartProcess(string exePath, IEnumerable<string> args, string workDir, bool showWindow)
        {
            Program = exePath;
            Args = args.ToArray();
        }
    }
}
