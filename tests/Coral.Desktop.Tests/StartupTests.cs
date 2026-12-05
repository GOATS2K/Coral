using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Xunit;

namespace Coral.Desktop.Tests;

public class StartupTests
{
    [Fact]
    public void WithoutLibmpvTheAppStartsWithNoAudioAndSaysWhy()
    {
        var before = Console.Error;
        var err = new StringWriter();
        Console.SetError(err);
        try
        {
            var engine = App.CreateEngine(() => throw new DllNotFoundException("libmpv wasn’t found."));
            Assert.IsType<NoAudioEngine>(engine);
            engine.Replace(new Uri("https://example.invalid/a.flac")); // plays nothing, throws nothing
            engine.Dispose();
            Assert.Contains("audio engine unavailable", err.ToString());
            Assert.Contains("libmpv wasn’t found.", err.ToString());
        }
        finally
        {
            Console.SetError(before);
        }
    }

    [Fact]
    public void StderrGoesToTheLogFileTimestampedFromManyThreads()
    {
        var dir = Directory.CreateTempSubdirectory("coral-log");
        var echo = new StringWriter();
        try
        {
            using (var log = LogFile.Open(dir.FullName, echo: echo))
            {
                Parallel.For(0, 200, i => log.Writer.WriteLine($"[Coral] line {i}"));
                log.Writer.Write("[Coral] in ");
                log.Writer.WriteLine("two parts");
                log.Flush(TimeSpan.FromSeconds(5));
            }
            var lines = File.ReadAllLines(Path.Combine(dir.FullName, "coral-desktop.log"));
            Assert.Equal(201, lines.Length);
            Assert.All(lines, l => Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} [+-]\d\d:\d\d \[Coral\] ", l));
            Assert.Equal(200, lines.Count(l => l.Contains("[Coral] line ")));
            Assert.EndsWith("[Coral] in two parts", lines[^1]);
            Assert.Contains("[Coral] line 199", echo.ToString()); // still on stderr
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void PastItsCapTheLogStartsOverKeepingOnePreviousFile()
    {
        var dir = Directory.CreateTempSubdirectory("coral-log");
        try
        {
            using (var log = LogFile.Open(dir.FullName, maxBytes: 4096, echo: TextWriter.Null))
            {
                for (var i = 0; i < 300; i++)
                {
                    log.Writer.WriteLine($"[Coral] line {i} {new string('x', 40)}");
                    log.Flush(TimeSpan.FromSeconds(5));
                }
            }
            var current = new FileInfo(Path.Combine(dir.FullName, "coral-desktop.log"));
            var previous = new FileInfo(Path.Combine(dir.FullName, "coral-desktop.1.log"));
            Assert.True(previous.Exists);
            Assert.InRange(current.Length, 1, 4096 + 200);
            Assert.InRange(previous.Length, 4096, 4096 + 200);
            Assert.Contains("[Coral] line 299", File.ReadAllText(current.FullName));
            Assert.Equal(2, dir.GetFiles().Length);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class RenameDeviceTests
{
    [Fact]
    public async Task AFailedRenameKeepsTheDialogAndSaysSo()
    {
        var saved = new List<string?>();
        var fail = true;
        var dialog = new Coral.Desktop.ViewModels.RenameDeviceDialog("satellite", name =>
        {
            if (fail) throw new HttpRequestException("connection refused");
            saved.Add(name);
            return Task.CompletedTask;
        }) { Name = "  Studio  " };
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Couldn’t rename this computer. Try again.", dialog.Error);
        Assert.Empty(saved);

        fail = false;
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Null(dialog.Error);
        Assert.Equal(["Studio"], saved);
    }

    [Fact]
    public void PlayingBarsMoveLikeTheWebs()
    {
        // At 0s the third bar is at its floor; the others are a third and two thirds of the way up (−0.3s, −0.6s).
        Assert.Equal(0.35, Coral.Desktop.Views.PlayingBars.Scale(2, 0), 3);
        Assert.InRange(Coral.Desktop.Views.PlayingBars.Scale(0, 0), 0.4, 0.75);
        Assert.InRange(Coral.Desktop.Views.PlayingBars.Scale(1, 0), 0.6, 1);
        // 0.9s later the third bar is at the top, and it comes back down (alternate).
        Assert.Equal(1, Coral.Desktop.Views.PlayingBars.Scale(2, 0.9), 3);
        Assert.Equal(0.35, Coral.Desktop.Views.PlayingBars.Scale(2, 1.8), 3);
        Assert.Equal(0.5, Coral.Desktop.Views.PlayingBars.EaseInOut(0.5), 3);
        Assert.InRange(Coral.Desktop.Views.PlayingBars.EaseInOut(0.25), 0.12, 0.14); // cubic-bezier(.42,0,.58,1) at .25 ≈ .129
    }
}
