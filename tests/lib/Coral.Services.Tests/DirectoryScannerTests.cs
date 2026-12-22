using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

public class DirectoryScannerTests
{
    [Theory]
    [InlineData("a.flac")]
    [InlineData("a.aiff")]
    [InlineData("a.wv")]
    [InlineData("a.ape")]
    [InlineData("a.wma")]
    [InlineData("a.dsf")]
    [InlineData("a.dff")]
    [InlineData("A.WMA")]
    public void IsAudioPath_AudioFile_IsTrue(string path) => Assert.True(DirectoryScanner.IsAudioPath(path));

    [Theory]
    [InlineData("cover.jpg")]
    [InlineData("a.wvc")]   // WavPack correction data, next to its .wv
    [InlineData("a.cue")]
    [InlineData("flac")]
    public void IsAudioPath_OtherFile_IsFalse(string path) => Assert.False(DirectoryScanner.IsAudioPath(path));
}
