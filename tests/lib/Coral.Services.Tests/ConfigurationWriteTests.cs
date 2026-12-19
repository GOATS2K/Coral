using Coral.Configuration;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Saving config.json. Each test uses its own folder and never the static configuration.</summary>
public sealed class ConfigurationWriteTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"coral-config-write-{Guid.NewGuid():N}");
    private string ConfigFile => Path.Combine(_folder, "config.json");

    public ConfigurationWriteTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task WriteOwnerOnly_FileIsBeingRead_SavesWhenTheReaderIsDone()
    {
        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, "old");
        Task write;
        using (File.OpenRead(ConfigFile))
            write = Task.Run(() => ApplicationConfiguration.WriteOwnerOnly(ConfigFile, "new"));

        await write;

        Assert.Equal("new", File.ReadAllText(ConfigFile));
        Assert.Equal([ConfigFile], Directory.GetFiles(_folder));
    }

    [Fact]
    public void WriteOwnerOnly_ReaderNeverLetsGo_FailsAndKeepsTheOldFile()
    {
        if (!OperatingSystem.IsWindows())
            return; // Only Windows refuses to replace an open file.

        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, "old");
        using (File.OpenRead(ConfigFile))
            Assert.Throws<UnauthorizedAccessException>(() => ApplicationConfiguration.WriteOwnerOnly(ConfigFile, "new"));

        Assert.Equal("old", File.ReadAllText(ConfigFile));
        Assert.Equal([ConfigFile], Directory.GetFiles(_folder));
    }

    [Fact]
    public void WriteOwnerOnly_FileIsOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
            return; // Unix permissions only.

        ApplicationConfiguration.WriteOwnerOnly(ConfigFile, "secret");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ConfigFile));
    }
}
