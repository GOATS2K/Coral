using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// The real app, started and ended in a process of its own (Coral.Desktop.Tests.Runner), and what its next start says.
/// </summary>
public class CrashTests
{
    private readonly string _data = TestTemp.Dir("crash").FullName;
    private const string Closed = "toast: " + Problems.Closed;

    private sealed record Ended(int ExitCode, IReadOnlyList<string> Lines)
    {
        public string Output => string.Join("\n", Lines);
        public int Count(string line) => Lines.Count(l => l == line);
    }

    /// <param name="how">What the runner does once its window is open.</param>
    /// <param name="record">The system's crash record of the run before.</param>
    /// <param name="stop">For "wait": ends the process from outside.</param>
    private async Task<Ended> Run(string how, string? record = null, Action<Process>? stop = null, string? data = null)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            [Path.Combine(AppContext.BaseDirectory, "Coral.Desktop.Tests.Runner.dll"), how])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        start.Environment[AppData.Variable] = data ?? _data;
        start.Environment["CORAL_Paths__Data"] = Path.Combine(_data, "server");
        if (record is not null) start.Environment["RUNNER_RECORD"] = record;

        var lines = new ConcurrentQueue<string>();
        using var process = new Process { StartInfo = start };
        void Read(string? line)
        {
            if (line is null) return;
            lines.Enqueue(line);
            if (line == "ending: wait") stop?.Invoke(process);
        }
        process.OutputDataReceived += (_, e) => Read(e.Data);
        process.ErrorDataReceived += (_, e) => Read(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw new TimeoutException($"the app didn't end ({how}):\n{string.Join("\n", lines)}");
        }
        return new Ended(process.ExitCode, [.. lines]);
    }

    private string Mark => Path.Combine(_data, "running.json");
    private string Log => File.ReadAllText(Path.Combine(_data, "logs", "coral-desktop.log"));

    [Fact]
    public async Task An_error_on_another_thread_ends_it_and_the_next_start_says_so_once()
    {
        var crash = await Run("thread");
        Assert.NotEqual(0, crash.ExitCode);
        Assert.DoesNotContain("box:", crash.Output);
        Assert.Contains("unhandled: System.InvalidOperationException: test: another thread", Log);
        Assert.True(JsonSerializer.Deserialize<Run>(File.ReadAllText(Mark), CoralApi.Json)!.Crashed);

        var next = await Run("close");
        Assert.Equal(0, next.ExitCode);
        Assert.Equal(1, next.Count(Closed));

        Assert.DoesNotContain("toast:", (await Run("close")).Output);
    }

    /// <summary>The window can't be drawn any more, so it can't go on.</summary>
    [Fact]
    public async Task A_control_that_never_draws_ends_it_and_the_next_start_says_so()
    {
        var run = await Run("broken-window");
        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("the window can't be drawn any more: ending", Log);
        Assert.Contains("NeverDraws.Render", Log);
        Assert.Equal(1, (await Run("close")).Count(Closed));
    }

    [Fact]
    public async Task A_native_crash_needs_the_systems_record()
    {
        Assert.NotEqual(0, (await Run("abort")).ExitCode);
        Assert.False(JsonSerializer.Deserialize<Run>(File.ReadAllText(Mark), CoralApi.Json)!.Crashed);
        var mark = File.ReadAllText(Mark);

        Assert.DoesNotContain("toast:", (await Run("close")).Output);

        File.WriteAllText(Mark, mark);
        Assert.Equal(1, (await Run("close", record: "SIGABRT (test)")).Count(Closed));
        Assert.Contains("didn't close normally: SIGABRT (test)", Log);
    }

    [Fact]
    public async Task A_kill_leaves_no_message()
    {
        Assert.NotEqual(0, (await Run("wait", stop: p => p.Kill())).ExitCode);
        Assert.True(File.Exists(Mark));
        Assert.DoesNotContain("toast:", (await Run("close")).Output);
    }

    /// <summary>A record can be about another program: it is only looked for after a run that didn't close.</summary>
    [Theory]
    [InlineData("close")]
    [InlineData("SIGTERM")]
    [InlineData("closing-error")]
    public async Task A_close_leaves_no_mark(string how)
    {
        var term = how == "SIGTERM";
        if (term && OperatingSystem.IsWindows()) return;
        var closed = await Run(term ? "wait" : how, stop: p => Process.Start("kill", ["-TERM", $"{p.Id}"]).WaitForExit());
        Assert.Equal(0, closed.ExitCode);
        Assert.DoesNotContain("box:", closed.Output);
        Assert.False(File.Exists(Mark));
        Assert.DoesNotContain("toast:", (await Run("close", record: "SIGSEGV (test)")).Output);
    }

    [Fact]
    public async Task An_error_on_the_windows_thread_doesnt_end_it()
    {
        var run = await Run("survive");
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(1, run.Count("toast: Something went wrong."));
        Assert.Contains("test: posted", Log);
        Assert.False(File.Exists(Mark));
    }

    [Fact]
    public async Task Before_the_window_a_message_box_says_so_and_the_next_start_is_quiet()
    {
        var run = await Run("before-window");
        Assert.NotEqual(0, run.ExitCode);
        Assert.Equal(1, run.Count($"box: Coral can’t start | Something went wrong. The log is here: {Path.Combine(_data, "logs", "coral-desktop.log")}"));
        Assert.Contains("test: before the window", Log);
        Assert.DoesNotContain("toast:", (await Run("close")).Output);
    }

    /// <summary>Before the log is open: another Coral may be running and own it, so the error is in the launches log.</summary>
    [Fact]
    public async Task An_error_before_the_log_is_open_gets_a_message_box_too()
    {
        var run = await Run("no-mutex");
        var log = Path.Combine(_data, "logs", "coral-desktop.launches.log");
        Assert.NotEqual(0, run.ExitCode);
        Assert.Equal(1, run.Count($"box: Coral can’t start | Something went wrong. The log is here: {log}"));
        Assert.Contains("System.UnauthorizedAccessException: test: the mutex", File.ReadAllText(log));
        Assert.Contains("   at ", File.ReadAllText(log));
        Assert.False(File.Exists(Path.Combine(_data, "logs", "coral-desktop.log")));
    }

    [Fact]
    public async Task A_folder_that_cant_be_written_gets_a_message_box()
    {
        var file = Path.Combine(_data, "a-file");
        File.WriteAllText(file, "");
        var folder = Path.Combine(file, "data");
        var run = await Run("close", data: folder);
        Assert.Equal(1, run.ExitCode);
        Assert.Equal(1, run.Count($"box: Coral can’t start | Coral can’t write to this folder: {folder}"));
    }

    [Fact]
    public async Task Damaged_settings_are_kept_and_the_app_opens()
    {
        const string damaged = "{\"server\": \"http://exam";
        File.WriteAllText(Path.Combine(_data, "prefs.json"), damaged);
        var run = await Run("close");
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(1, run.Count("toast: Coral can’t read your settings"));
        Assert.Equal(damaged, File.ReadAllText(Path.Combine(_data, "prefs.broken.json")));
        Assert.DoesNotContain("toast:", (await Run("close")).Output);
    }
}

/// <summary>What the systems' crash records look like, and which ones are about Coral's last run.</summary>
[Collection(nameof(ConsoleError))]
public class CrashRecordTests
{
    // Windows 11 names the data. Windows 10 has only its order.
    private const string Windows11 = """
        <Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Application Error'/><EventID>1000</EventID></System>
        <EventData><Data Name='AppName'>Coral.Desktop.exe</Data><Data Name='AppVersion'>2.1.0.0</Data><Data Name='AppTimeStamp'>68a1b2c3</Data>
        <Data Name='ModuleName'>libmpv-2.dll</Data><Data Name='ModuleVersion'>0.0.0.0</Data><Data Name='ModuleTimeStamp'>68a1b2c3</Data>
        <Data Name='ExceptionCode'>c0000005</Data><Data Name='FaultingOffset'>000000000001a2b3</Data><Data Name='ProcessId'>0x1a2c</Data></EventData></Event>
        """;
    private const string Windows10 = """
        <Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Application Error'/><EventID>1000</EventID></System>
        <EventData><Data>Coral.Desktop.exe</Data><Data>2.1.0.0</Data><Data>68a1b2c3</Data><Data>libmpv-2.dll</Data><Data>0.0.0.0</Data><Data>68a1b2c3</Data>
        <Data>c0000005</Data><Data>000000000001a2b3</Data><Data>1a2c</Data><Data>01dc7500aabbccdd</Data></EventData></Event>
        """;

    [Theory]
    [InlineData(Windows11)]
    [InlineData(Windows10)]
    public void Windows(string xml)
    {
        Assert.Equal("exception c0000005 in libmpv-2.dll (Windows event log)", CrashRecords.FromEvent(xml, 0x1a2c));
        Assert.Null(CrashRecords.FromEvent(xml, 0x1a2d));
    }

    [Theory]
    [InlineData("309", 4321, true)]
    [InlineData("309", 4322, false)]
    [InlineData("298", 4321, false)] // the system closed programs to free memory
    public void Mac(string type, int processId, bool found) =>
        Assert.Equal(found, CrashRecords.IsCrashReport($$"""
            {"app_name":"Coral","timestamp":"2026-12-25 10:00:00.00 +0100","bug_type":"{{type}}","os_version":"macOS 27.2.1"}
            {
              "pid" : 4321,
              "procName" : "Coral.Desktop",
              "exception" : {"type":"EXC_BAD_ACCESS","signal":"SIGSEGV"}
            }
            """, processId));

    [Fact]
    public void Mac_reads_only_reports_from_after_the_start()
    {
        var folder = TestTemp.Dir("ips").FullName;
        var report = Path.Combine(folder, "Coral-2026-12-25-100000.ips");
        File.WriteAllText(report, "{\"bug_type\":\"309\"}\n{\"pid\":4321}");
        File.WriteAllText(Path.Combine(folder, "Other.ips"), "not a report\nat all");
        var before = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            Assert.Equal(report, CrashRecords.FromReports(new Run(4321, DateTimeOffset.Now.AddMinutes(-1)), folder));
            Assert.Null(CrashRecords.FromReports(new Run(4321, DateTimeOffset.Now.AddMinutes(1)), folder));
            Assert.Null(CrashRecords.FromReports(new Run(4321, DateTimeOffset.Now), Path.Combine(folder, "none")));
        }
        finally
        {
            Console.SetError(before);
        }
    }

    [Theory]
    [InlineData(11, 4321, "SIGSEGV (coredumpctl info 4321)")]
    [InlineData(3, 4321, null)] // SIGQUIT: someone asked for a core dump
    [InlineData(11, 4322, null)]
    public void Linux(int signal, int processId, string? found) =>
        Assert.Equal(found, CrashRecords.FromList($$"""
            [{"time":1798189200000000,"pid":4321,"uid":1000,"gid":1000,"sig":{{signal}},"corefile":"present","exe":"/opt/Coral.Desktop","size":123456}]
            """, processId));
}

[Collection(nameof(ConsoleError))]
public class SettingsFileTests
{
    private readonly string _folder = TestTemp.Dir("settings").FullName;
    private string SettingsFile => Path.Combine(_folder, "prefs.json");

    [Fact]
    public void A_damaged_file_is_kept_before_a_save()
    {
        File.WriteAllText(SettingsFile, "{\"zoom\": 1.2");
        var store = new PreferencesStore(_folder);
        Assert.Equal(new Preferences(), store.Load());
        Assert.True(store.Failed);
        store.Save(new Preferences(Zoom: 1.5));
        Assert.Equal("{\"zoom\": 1.2", File.ReadAllText(Path.Combine(_folder, "prefs.broken.json")));
        Assert.Equal(1.5, new PreferencesStore(_folder).Load().Zoom);
        Assert.True(store.Failed); // still, when it is read again in the same run
    }

    /// <summary>The file can't be opened (here another handle has it): nothing is written over it.</summary>
    [Fact]
    public void A_file_that_cant_be_opened_is_left_alone()
    {
        new PreferencesStore(_folder).Save(new Preferences(Zoom: 1.2));
        var store = new PreferencesStore(_folder);
        using (new FileStream(SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(store.Load().Zoom);
        Assert.True(store.Failed);
        store.Save(new Preferences(Zoom: 1.5));
        Assert.Equal(1.2, new PreferencesStore(_folder).Load().Zoom);
    }

    [Fact]
    public void No_file_yet_is_fine()
    {
        var store = new PreferencesStore(_folder);
        Assert.Equal(new Preferences(), store.Load());
        Assert.False(store.Failed);
    }
}
