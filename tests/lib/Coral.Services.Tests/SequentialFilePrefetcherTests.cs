using Coral.Services;
using Xunit;

namespace Coral.Services.Tests;

public class SequentialFilePrefetcherTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"coral-prefetch-{Guid.NewGuid():N}");

    public SequentialFilePrefetcherTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task Start_DeliversAllItems_IncludingMissingFiles()
    {
        var existing = Path.Combine(_dir, "track1.bin");
        await File.WriteAllBytesAsync(existing, new byte[64 * 1024]);
        var missing = Path.Combine(_dir, "missing.bin");

        var items = new[] { existing, missing };
        var reader = SequentialFilePrefetcher.Start(items, p => p, ahead: 2);

        var received = new List<string>();
        await foreach (var item in reader.ReadAllAsync())
            received.Add(item);

        Assert.Equal(items, received);
    }

    [Fact]
    public async Task Start_RespectsCancellation()
    {
        using var cts = new CancellationTokenSource();
        var items = Enumerable.Range(0, 100).Select(i => Path.Combine(_dir, $"{i}.bin")).ToArray();
        var reader = SequentialFilePrefetcher.Start(items, p => p, ahead: 1, cts.Token);

        Assert.True(await reader.WaitToReadAsync(cts.Token));
        Assert.True(reader.TryRead(out _));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in reader.ReadAllAsync(cts.Token)) { }
        });
    }
}
