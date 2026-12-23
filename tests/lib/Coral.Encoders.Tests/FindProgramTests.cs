using Xunit;

namespace Coral.Encoders.Tests;

/// <summary><see cref="CommonEncoderMethods.FindProgram(string, string?, string?)"/>: the app's folder before PATH.</summary>
public sealed class FindProgramTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("coral-find-").FullName;
    private static readonly string Name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

    // On Windows the match comes from PATHEXT (ffmpeg.EXE), and file names there ignore case.
    private static readonly bool IgnoreCase = OperatingSystem.IsWindows();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Folder(string name, bool withProgram)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        if (withProgram) File.WriteAllText(Path.Combine(folder, Name), "");
        return folder;
    }

    [Fact]
    public void AppFolderComesBeforePath()
    {
        var app = Folder("app", true);
        var onPath = Folder("bin", true);

        Assert.Equal(Path.Combine(app, Name), CommonEncoderMethods.FindProgram("ffmpeg", app, onPath), ignoreCase: IgnoreCase);
    }

    [Fact]
    public void NotNextToTheApp_PathIsUsed()
    {
        var app = Folder("app", false);
        var first = Folder("first", false);
        var second = Folder("second", true);

        Assert.Equal(Path.Combine(second, Name),
            CommonEncoderMethods.FindProgram("ffmpeg", app, first + Path.PathSeparator + second), ignoreCase: IgnoreCase);
    }

    [Fact]
    public void Nowhere_Null() =>
        Assert.Null(CommonEncoderMethods.FindProgram("ffmpeg", Folder("app", false), Folder("bin", false)));
}
