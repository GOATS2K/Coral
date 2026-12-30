using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Xunit;

namespace Coral.Desktop.Tests;

[Collection(nameof(ConsoleError))]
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
            Assert.Equal(AudioEngineProblem.NotFound, Assert.IsType<NoAudioEngine>(engine).Failure?.Kind);
            engine.Play(new AudioEntry(new Uri("https://example.invalid/a.flac"))); // plays nothing, throws nothing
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
        var dir = TestTemp.Dir("coral-log");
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
        var dir = TestTemp.Dir("coral-log");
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
    public void WithoutAudioTheAudioDialogShowsOncePerLaunch()
    {
        var player = new Player(new NoAudioEngine(), () => null) { Autoplay = false };
        var shell = new Coral.Desktop.ViewModels.ShellViewModel(player,
            new SessionStore(Path.Combine(TestTemp.Root, "coral-startup-tests", Guid.NewGuid().ToString("N"))), null);
        shell.WarnIfNoAudio();
        Assert.IsType<Coral.Desktop.ViewModels.AudioEngineDialog>(shell.Modal);

        shell.CloseModalCommand.Execute(null);
        shell.WarnIfNoAudio(); // signing in again in the same run
        Assert.Null(shell.Modal);
    }

    [Fact]
    public void WithAudioThereIsNoAudioDialog()
    {
        var player = new Player(new FakeEngine(), () => null) { Autoplay = false };
        var shell = new Coral.Desktop.ViewModels.ShellViewModel(player,
            new SessionStore(Path.Combine(TestTemp.Root, "coral-startup-tests", Guid.NewGuid().ToString("N"))), null);
        shell.WarnIfNoAudio();
        Assert.Null(shell.Modal);
    }

    [Fact]
    public void ShowLogsProgramSelectsTheLogOnMacAndOpensItsFolderElsewhere()
    {
        var file = Path.Combine(TestTemp.Dir("coral-reveal").FullName, "coral-desktop.log");
        File.WriteAllText(file, "");
        var start = FileReveal.Command(file);
        if (OperatingSystem.IsWindows())
        {
            // The fallback after the shell's own call (WindowsShell) failed.
            Assert.Equal("explorer.exe", start.FileName);
            Assert.Equal([Path.GetDirectoryName(file)!], start.ArgumentList);
        }
        else if (OperatingSystem.IsMacOS())
            Assert.Equal(["-R", file], start.ArgumentList);
        else
            Assert.Equal([Path.GetDirectoryName(file)!], start.ArgumentList);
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

    private static readonly string Folder = Path.Combine(TestTemp.Root, "coral-app");
    private static string In(string name) => Path.Combine(Folder, name);

    [Fact]
    public void NothingThereIsNotFoundWithThePlacesLookedIn()
    {
        var e = Assert.Throws<AudioEngineException>(() => LibMpv.Find([In("libmpv-2.dll"), In("mpv-2.dll"), "libmpv-2.dll", "mpv-2.dll"],
            name => throw new DllNotFoundException($"{name}: The specified module could not be found."), _ => false, "libmpv-2.dll"));
        Assert.Equal(AudioEngineProblem.NotFound, e.Failure.Kind);
        Assert.Equal([Folder, AudioEngineFailure.SystemPath], e.Failure.Searched);
        Assert.Equal($"{Folder} and the system’s library path", Coral.Desktop.ViewModels.AudioEngineDialog.Places(e.Failure.Searched));
    }

    [Theory]
    [InlineData(AudioEngineProblem.NotFound, "Coral needs libmpv to play music on this computer. You can browse and play on your other devices.")]
    [InlineData(AudioEngineProblem.LoadFailed, "Coral needs libmpv to play music. It didn’t load, so music can’t play on this computer. You can browse and play on your other devices.")]
    [InlineData(AudioEngineProblem.StartFailed, "Coral needs libmpv to play music. It didn’t start, so music can’t play on this computer. You can browse and play on your other devices.")]
    public void AudioEngineDialogSaysWhatHappened(AudioEngineProblem kind, string body)
    {
        var dialog = new Coral.Desktop.ViewModels.AudioEngineDialog(new AudioEngineFailure(kind, "libmpv-2.dll", [Folder]), () => { });
        Assert.Equal(body, dialog.Body);
    }

    [Fact]
    public void AFileThatIsThereButDoesntLoadIsLoadFailedWithAPlainReason()
    {
        var e = Assert.Throws<AudioEngineException>(() => LibMpv.Find([In("libmpv-2.dll"), "libmpv-2.dll"],
            name => throw new BadImageFormatException("An attempt was made to load a program with an incorrect format."),
            path => path == In("libmpv-2.dll"), "libmpv-2.dll"));
        Assert.Equal(AudioEngineProblem.LoadFailed, e.Failure.Kind);
        Assert.Equal(In("libmpv-2.dll"), e.Failure.Path);
        Assert.Equal(LoadFailureReason.WrongProcessor, e.Failure.Reason);
    }

    [Fact]
    public void ALaterCandidateThatLoadsWins()
    {
        var handle = LibMpv.Find([In("libmpv-2.dll"), "libmpv-2.dll"],
            name => name == "libmpv-2.dll" ? 42 : throw new DllNotFoundException("no"), _ => false, "libmpv-2.dll");
        Assert.Equal(42, handle);
    }

    [Theory]
    [InlineData("dlopen(/x/libmpv.2.dylib, 0x0001): tried: '/x/libmpv.2.dylib' (mach-o file, but is an incompatible architecture (have 'x86_64', need 'arm64'))", LoadFailureReason.WrongProcessor)]
    [InlineData("libmpv.so.2: wrong ELF class: ELFCLASS32", LoadFailureReason.WrongProcessor)]
    [InlineData("Unable to load DLL 'C:\\Coral\\libmpv-2.dll' or one of its dependencies: The specified module could not be found. (0x8007007E)", LoadFailureReason.MissingDependency)]
    [InlineData("dlopen(/x/libmpv.2.dylib, 0x0001): Library not loaded: /opt/homebrew/opt/ffmpeg/lib/libavcodec.61.dylib", LoadFailureReason.MissingDependency)]
    [InlineData("libavcodec.so.61: cannot open shared object file: No such file or directory", LoadFailureReason.MissingDependency)]
    [InlineData("dlopen(/x/libmpv.2.dylib, 0x0001): code signature in '/x/libmpv.2.dylib' not valid for use in process", LoadFailureReason.Blocked)]
    [InlineData("Unable to load DLL 'libmpv-2.dll': Access is denied. (0x80070005)", LoadFailureReason.Blocked)]
    [InlineData("dlopen(/x/libmpv.2.dylib, 0x0001): Symbol not found: _av_frame_new", LoadFailureReason.OlderVersion)]
    [InlineData("something else entirely", LoadFailureReason.Unknown)]
    public void LoaderMessagesBecomePlainReasons(string message, LoadFailureReason reason) =>
        Assert.Equal(reason, LibMpv.Classify(new DllNotFoundException(message)));

    [Fact]
    public void TheDialogSaysWhatWentWrongForEachKind()
    {
        var notFound = new Coral.Desktop.ViewModels.AudioEngineDialog(
            new AudioEngineFailure(AudioEngineProblem.NotFound, "libmpv-2.dll", [@"C:\Program Files\Coral", AudioEngineFailure.SystemPath]), () => { });
        Assert.Equal("Coral can’t find libmpv", notFound.Title);
        Assert.Equal("Looked for libmpv-2.dll in", notFound.DetailHead);
        Assert.Equal(@"C:\Program Files\Coral and the system’s library path", notFound.DetailBody);

        var load = new Coral.Desktop.ViewModels.AudioEngineDialog(new AudioEngineFailure(AudioEngineProblem.LoadFailed, "libmpv-2.dll", [],
            @"C:\Program Files\Coral\libmpv-2.dll", LoadFailureReason.WrongProcessor), () => { });
        Assert.Equal("Coral can’t load libmpv", load.Title);
        Assert.Equal(@"C:\Program Files\Coral\libmpv-2.dll", load.DetailHead);
        Assert.Equal("It was built for a different processor.", load.DetailBody);

        var start = new Coral.Desktop.ViewModels.AudioEngineDialog(
            new AudioEngineFailure(AudioEngineProblem.StartFailed, "libmpv-2.dll", [], Detail: "unsupported parameter"), () => { });
        Assert.Equal("Coral can’t start libmpv", start.Title);
        Assert.Equal("libmpv said", start.DetailHead);
        Assert.Equal("unsupported parameter", start.DetailBody);

        // Nothing said anything: one line, no "libmpv said".
        var silent = new Coral.Desktop.ViewModels.AudioEngineDialog(new AudioEngineFailure(AudioEngineProblem.StartFailed, "libmpv-2.dll", []), () => { });
        Assert.False(silent.HasDetailHead);
        Assert.Equal("It couldn’t create a player.", silent.DetailBody);

        // An unrecognised loader error: the path alone.
        var unknown = new Coral.Desktop.ViewModels.AudioEngineDialog(new AudioEngineFailure(AudioEngineProblem.LoadFailed, "libmpv-2.dll", [], "/x/libmpv.2.dylib"), () => { });
        Assert.Equal("/x/libmpv.2.dylib", unknown.DetailHead);
        Assert.False(unknown.HasDetailBody);
    }

    [Fact]
    public void AnAudioEngineExceptionKeepsItsFailureThroughWrapping()
    {
        var failure = new AudioEngineFailure(AudioEngineProblem.StartFailed, "libmpv-2.dll", [], Detail: "x");
        var wrapped = new TypeInitializationException("Coral", new AudioEngineException(failure, "x"));
        Assert.Same(failure, App.FailureOf(wrapped));
        Assert.Equal(AudioEngineProblem.StartFailed, App.FailureOf(new InvalidOperationException("?")).Kind);
    }

    [Fact]
    public void OnLinuxTheFixPointsToThePackageManager()
    {
        AudioEngineFailure missing = new(AudioEngineProblem.NotFound, "libmpv.so.2", []),
            broken = new(AudioEngineProblem.LoadFailed, "libmpv.so.2", [], Reason: LoadFailureReason.MissingDependency),
            older = new(AudioEngineProblem.LoadFailed, "libmpv.so.2", [], Reason: LoadFailureReason.OlderVersion),
            start = new(AudioEngineProblem.StartFailed, "libmpv.so.2", []);
        static string Fix(AudioEngineFailure f, bool linux) => Coral.Desktop.ViewModels.AudioEngineDialog.FixFor(f, linux);
        static string Banner(AudioEngineFailure? f, bool linux) => Coral.Desktop.ViewModels.AudioEngineDialog.BannerFor(f, linux);

        Assert.Equal("Install libmpv with your package manager, then reopen Coral.", Fix(missing, linux: true));
        Assert.Equal("Install libmpv with your package manager, then reopen Coral.", Fix(broken, linux: true));
        Assert.Equal("Update libmpv with your package manager, then reopen Coral.", Fix(older, linux: true));
        Assert.Equal("Reinstall Coral to fix it.", Fix(start, linux: true));
        Assert.All(new[] { missing, broken, older, start }, f => Assert.Equal("Reinstall Coral to fix it.", Fix(f, linux: false)));

        Assert.Equal("Coral can’t find libmpv. Install it with your package manager.", Banner(missing, linux: true));
        Assert.Equal("Coral can’t find libmpv. Install it with your package manager.", Banner(null, linux: true));
        Assert.Equal("Coral can’t load libmpv. Update it with your package manager.", Banner(older, linux: true));
        Assert.Equal("Coral can’t start libmpv. Reinstall Coral to fix it.", Banner(start, linux: true));
        Assert.Equal("Coral can’t find libmpv. Reinstall Coral to fix it.", Banner(missing, linux: false));
    }
}
