using Xunit;

namespace Coral.Encoders.Tests;

/// <summary>
/// <see cref="BundledPrograms.UseOwn"/> with shell scripts in a temp folder as the programs (Linux and macOS; Windows
/// needs real .exe files). Each test puts PATH back.
/// </summary>
public sealed class BundledProgramsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("coral-programs-").FullName;
    private readonly string? _path = Environment.GetEnvironmentVariable("PATH");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _path);
        BundledPrograms.StartTimeout = TimeSpan.FromSeconds(20);
        Directory.Delete(_folder, recursive: true);
    }

    private void Program(string name, string script)
    {
        var file = Path.Combine(_folder, name);
        File.WriteAllText(file, "#!/bin/sh\n" + script + "\n");
        SetMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void SetMode(string file, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, mode);
    }

    private static string? FirstOnPath() =>
        Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator).FirstOrDefault();

    [SkippableFact]
    public void BothStart_FolderGoesFirstOnPathOnce()
    {
        Skip.If(OperatingSystem.IsWindows());
        Program("ffmpeg", "echo ffmpeg version test");
        Program("ffprobe", "echo ffprobe version test");

        var first = BundledPrograms.UseOwn(_folder);
        var again = BundledPrograms.UseOwn(_folder);

        Assert.Equal(new BundledProgramsResult(_folder, true, true, null), first);
        Assert.True(again.Used);
        Assert.Equal(_folder, FirstOnPath());
        Assert.Equal(_path is { Length: > 0 } ? _folder + Path.PathSeparator + _path : _folder,
            Environment.GetEnvironmentVariable("PATH"));
        Assert.Same(again, BundledPrograms.Last);
    }

    [Fact]
    public void NoPrograms_PathStays()
    {
        var result = BundledPrograms.UseOwn(_folder);

        Assert.Equal(new BundledProgramsResult(_folder, false, false, null), result);
        Assert.Equal(_path, Environment.GetEnvironmentVariable("PATH"));
    }

    [SkippableFact]
    public void OnlyFfmpeg_PathStays()
    {
        Skip.If(OperatingSystem.IsWindows());
        Program("ffmpeg", "exit 0");

        Assert.False(BundledPrograms.UseOwn(_folder).Found);
        Assert.Equal(_path, Environment.GetEnvironmentVariable("PATH"));
    }

    // As on a Linux with a glibc older than the programs': the loader prints why and exits with 1.
    [SkippableFact]
    public void OneDoesNotStart_PathStaysAndSaysWhy()
    {
        Skip.If(OperatingSystem.IsWindows());
        Program("ffmpeg", "exit 0");
        Program("ffprobe", "echo \"ffprobe: /lib/libc.so.6: version 'GLIBC_2.35' not found\" >&2; exit 1");

        var result = BundledPrograms.UseOwn(_folder);

        Assert.True(result.Found);
        Assert.False(result.Used);
        Assert.Equal("ffprobe exited with 1: ffprobe: /lib/libc.so.6: version 'GLIBC_2.35' not found", result.Problem);
        Assert.Equal(_path, Environment.GetEnvironmentVariable("PATH"));
    }

    [SkippableFact]
    public void NotExecutable_PathStays()
    {
        Skip.If(OperatingSystem.IsWindows());
        Program("ffmpeg", "exit 0");
        Program("ffprobe", "exit 0");
        SetMode(Path.Combine(_folder, "ffprobe"), UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var result = BundledPrograms.UseOwn(_folder);

        Assert.False(result.Used);
        Assert.StartsWith("ffprobe: ", result.Problem);
        Assert.Equal(_path, Environment.GetEnvironmentVariable("PATH"));
    }

    // A first start that waits for a virus scan or a slow SD card: still used, and the log says so.
    [SkippableFact]
    public void SlowToAnswer_StillUsed()
    {
        Skip.If(OperatingSystem.IsWindows());
        BundledPrograms.StartTimeout = TimeSpan.FromSeconds(1);
        Program("ffmpeg", "exit 0");
        Program("ffprobe", "sleep 5");

        var result = BundledPrograms.UseOwn(_folder);

        Assert.Equal(new BundledProgramsResult(_folder, true, true, null, "ffprobe"), result);
        Assert.Equal(_folder, FirstOnPath());
    }

    [SkippableFact]
    public void BothAreCheckedAtTheSameTime()
    {
        Skip.If(OperatingSystem.IsWindows());
        Program("ffmpeg", "sleep 2");
        Program("ffprobe", "sleep 2");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = BundledPrograms.UseOwn(_folder);

        Assert.True(result.Used);
        Assert.Null(result.Slow);
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.9, 3.5);
    }
}
