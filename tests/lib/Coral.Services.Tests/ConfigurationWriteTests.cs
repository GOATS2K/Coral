using System.Text.Json;
using Coral.Configuration;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// config.json is replaced in one step, so a reader never sees it empty or half-written, and the first config is
/// created once. Each test uses its own folder and never the static configuration.
/// </summary>
public sealed class ConfigurationWriteTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"coral-config-write-{Guid.NewGuid():N}");
    private string ConfigFile => Path.Combine(_folder, "config.json");

    public ConfigurationWriteTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Json(int version, int padding = 0) =>
        JsonSerializer.Serialize(new { Version = version, Padding = new string('x', padding) });

    private string[] TempFiles() => Directory.GetFiles(_folder, "*.tmp");

    [Fact]
    public async Task WriteOwnerOnly_WhileReadersRead_EveryReadIsWholeJson()
    {
        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(0));
        using var provider = new ShareDeleteFileProvider(_folder);
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(provider, "config.json", optional: false, reloadOnChange: false)
            .Build();
        const int writes = 2000;
        var done = 0;
        var reads = 0;
        // Each reader reads once before the writer starts, so the readers run while it writes on a busy machine too.
        using var start = new Barrier(3);

        void ReadBytes()
        {
            using var document = JsonDocument.Parse(ApplicationConfiguration.ReadConfigurationBytes(ConfigFile));
            Interlocked.Increment(ref reads);
        }

        void ReadConfiguration()
        {
            configuration.Reload();
            Assert.NotNull(configuration["Version"]);
            Interlocked.Increment(ref reads);
        }

        Task Reader(Action read) => Task.Factory.StartNew(() =>
        {
            try { read(); }
            finally { start.SignalAndWait(); } // a failed first read still lets the writer start, so the test can't hang
            while (Volatile.Read(ref done) == 0)
                read();
        }, TaskCreationOptions.LongRunning);

        var readers = new[] { Reader(ReadBytes), Reader(ReadConfiguration) };
        var writer = Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            // Sizes change on every write, so a half-written or mixed file can't parse.
            try
            {
                for (var i = 1; i <= writes; i++)
                    ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(i, padding: i % 7 * 500));
            }
            finally { Volatile.Write(ref done, 1); } // a failed write still stops the readers, so the test can't hang
        }, TaskCreationOptions.LongRunning);

        await Task.WhenAll([writer, .. readers]);

        Assert.True(reads >= 2);
        Assert.Equal(writes.ToString(), JsonDocument.Parse(File.ReadAllText(ConfigFile)).RootElement.GetProperty("Version").ToString());
        Assert.Empty(TempFiles());
    }

    [Fact]
    public void WriteOwnerOnly_WhileAReadStreamIsOpen_ReplacesTheFileAndTheStreamKeepsTheOldOne()
    {
        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(1));
        using var provider = new ShareDeleteFileProvider(_folder);
        using var open = provider.GetFileInfo("config.json").CreateReadStream();

        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(2));

        using var reader = new StreamReader(open);
        Assert.Equal(Json(1), reader.ReadToEnd());
        Assert.Equal(Json(2), File.ReadAllText(ConfigFile));
    }

    [Fact]
    public async Task CreateOwnerOnly_ManyAtOnce_ExactlyOneWinsAndItsFileStays()
    {
        const int callers = 16;
        using var start = new Barrier(callers);
        var results = await Task.WhenAll(Enumerable.Range(0, callers).Select(i => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            return ApplicationConfiguration.CreateOwnerOnly(ConfigFile, Json(i)) ? i : -1;
        }, TaskCreationOptions.LongRunning)));

        var winner = Assert.Single(results, r => r >= 0);
        Assert.Equal(Json(winner), File.ReadAllText(ConfigFile));
        Assert.Empty(TempFiles());
    }

    [Fact]
    public void CreateOwnerOnly_FileExists_KeepsIt()
    {
        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(1));

        Assert.False(ApplicationConfiguration.CreateOwnerOnly(ConfigFile, Json(2)));
        Assert.Equal(Json(1), File.ReadAllText(ConfigFile));
        Assert.Empty(TempFiles());
    }

    [Fact]
    public void WriteOwnerOnly_FileIsOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
            return; // Unix permissions only.

        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(1));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ConfigFile));

        ApplicationConfiguration.CreateOwnerOnly(Path.Combine(_folder, "new.json"), Json(1));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_folder, "new.json")));
    }

    [Fact]
    public async Task WriteOwnerOnly_WithReloadOnChange_ConfigurationReloads()
    {
        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(1));
        // The polling watcher (DOTNET_USE_POLLING_FILE_WATCHER, set in containers) compares write times, and two quick
        // writes can share one file system clock tick. Age the first file so the second is newer.
        File.SetLastWriteTimeUtc(ConfigFile, DateTime.UtcNow.AddHours(-1));
        using var provider = new ShareDeleteFileProvider(_folder);
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(provider, "config.json", optional: false, reloadOnChange: true)
            .Build();
        Assert.Equal("1", configuration["Version"]);

        var reloaded = new TaskCompletionSource();
        using var registration = Microsoft.Extensions.Primitives.ChangeToken.OnChange(
            configuration.GetReloadToken,
            () => { if (configuration["Version"] == "2") reloaded.TrySetResult(); });

        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, Json(2));

        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("2", configuration["Version"]);
    }
}
