using Coral.Configuration;
using Xunit;

namespace Coral.Services.Tests;

public class DataFolderLockTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"coral-lock-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Addresses_WildcardsBecomeLoopback_LoopbackHttpFirst()
    {
        var ordered = DataFolderLock.OrderAddresses([
            "http://192.168.1.5:5000",
            "https://localhost:5001",
            "http://+:80",
            "http://0.0.0.0:5000",
            "http://[::]:5002",
            "http://*:5003",
            "ftp://127.0.0.1:21",
        ]);

        Assert.Equal([
            "http://127.0.0.1",
            "http://127.0.0.1:5000",
            "http://[::1]:5002",
            "http://127.0.0.1:5003",
            "https://localhost:5001",
            "http://192.168.1.5:5000",
        ], ordered);
    }

    [Fact]
    public void Acquire_WhileHeld_ThrowsWithTheHoldersServerFile()
    {
        using var held = DataFolderLock.Acquire(_folder);
        held.WriteServerFile(DataFolderHolderKind.Standalone, ["http://0.0.0.0:5000"]);

        var inUse = Assert.Throws<DataFolderInUseException>(() => DataFolderLock.Acquire(_folder));

        Assert.Equal(Path.GetFullPath(_folder), inUse.Folder);
        Assert.Equal(DataFolderHolderKind.Standalone, inUse.Holder!.Kind);
        Assert.Equal(held.InstanceId, inUse.Holder.InstanceId);
        Assert.Equal(Environment.ProcessId, inUse.Holder.Pid);
        Assert.Equal(["http://127.0.0.1:5000"], inUse.Holder.Addresses);
    }

    [Fact]
    public void ServerFile_NamesTheKindInLowercase()
    {
        using var held = DataFolderLock.Acquire(_folder);
        held.WriteServerFile(DataFolderHolderKind.Embedded, []);

        Assert.Contains("\"kind\": \"embedded\"", File.ReadAllText(Path.Combine(_folder, DataFolderLock.ServerFileName)));
    }

    [Fact]
    public void Acquire_WhileHeldByAServerThatIsStarting_HasNoHolder()
    {
        using var held = DataFolderLock.Acquire(_folder);

        Assert.Null(Assert.Throws<DataFolderInUseException>(() => DataFolderLock.Acquire(_folder)).Holder);
    }

    [Fact]
    public void Acquire_AfterRelease_DeletesTheOldServerFile()
    {
        // A crash leaves the server file; only the lock says whether it is true
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, DataFolderLock.ServerFileName),
            """{ "kind": "standalone", "pid": 1, "instanceId": "old", "startedAt": "2026-01-01T00:00:00Z", "addresses": ["http://127.0.0.1:1"] }""");

        using var held = DataFolderLock.Acquire(_folder);

        Assert.False(File.Exists(Path.Combine(_folder, DataFolderLock.ServerFileName)));
    }

    [Fact]
    public void Dispose_ReleasesTheFolderAndRemovesTheServerFile()
    {
        var held = DataFolderLock.Acquire(_folder);
        held.WriteServerFile(DataFolderHolderKind.Embedded, ["http://127.0.0.1:5000"]);
        Assert.Empty(DataFolderLock.ReadHolder(_folder)!.Addresses);

        held.Dispose();

        Assert.False(File.Exists(Path.Combine(_folder, DataFolderLock.ServerFileName)));
        using var again = DataFolderLock.Acquire(_folder);
    }
}
