using Coral.Services.Sharing;
using Xunit;

namespace Coral.Services.Tests;

public class FileCodecsTests
{
    [Fact]
    public async Task AFile_IsReadOnceForManyVisitors_AndAgainWhenItIsReplaced()
    {
        var path = Path.GetTempFileName();
        try
        {
            var reads = 0;
            var answer = new TaskCompletionSource<string?>();
            var codecs = new FileCodecs(_ => { reads++; return answer.Task; });

            var visitors = Enumerable.Range(0, 20).Select(_ => codecs.Of(path)).ToList();
            answer.SetResult(null);
            Assert.All(await Task.WhenAll(visitors), Assert.Null);
            Assert.Equal(1, reads);

            // A read that failed is not remembered
            answer = new TaskCompletionSource<string?>();
            answer.SetResult("aac");
            Assert.Equal("aac", await codecs.Of(path));
            Assert.Equal("aac", await codecs.Of(path));
            Assert.Equal(2, reads);

            await File.WriteAllTextAsync(path, "another file");
            answer = new TaskCompletionSource<string?>();
            answer.SetResult("alac");
            Assert.Equal("alac", await codecs.Of(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
