using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>New music in a folder the system can't watch.</summary>
public sealed class FolderDatesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"coral-folder-dates-{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Changed_NewAlbum_OnceItsFilesAreCopied()
    {
        var artist = Directory.CreateDirectory(Path.Combine(_root, "Artist"));
        artist.LastWriteTimeUtc = DateTime.UtcNow.AddHours(-1);
        var dates = new FolderDates(_root, settle: TimeSpan.FromMinutes(5));
        Assert.False(dates.Changed(CancellationToken.None));
        Assert.False(dates.Changed(CancellationToken.None));

        var file = Path.Combine(artist.CreateSubdirectory("Album").CreateSubdirectory("CD1").FullName, "01.flac");
        File.WriteAllText(file, "half");
        dates.Changed(CancellationToken.None); // the new folders; the file is still being copied
        Assert.False(dates.Changed(CancellationToken.None));

        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-10));
        Assert.True(dates.Changed(CancellationToken.None));
        Assert.False(dates.Changed(CancellationToken.None));

        File.Delete(file);
        Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(file)!, DateTime.UtcNow.AddMinutes(-1));
        Assert.True(dates.Changed(CancellationToken.None));
    }
}
