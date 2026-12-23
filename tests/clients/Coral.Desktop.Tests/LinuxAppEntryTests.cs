using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>The AppImage's own entry in the app list. Plain files, so these run on every system.</summary>
public sealed class LinuxAppEntryTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-app-entry", Guid.NewGuid().ToString("N")).Replace('\\', '/');
    private string AppDir => _root + "/mount";
    private string Data => _root + "/share";

    public LinuxAppEntryTests()
    {
        Directory.CreateDirectory(AppDir);
        File.Copy(Path.Combine(Packaging(), "linux", "coral.desktop"), AppDir + "/coral.desktop");
        File.WriteAllBytes(AppDir + "/coral.png", [1, 2, 3]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Packaging()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Coral.sln"))) dir = dir.Parent;
        return Path.Combine(dir.FullName, "src", "clients", "Coral.Desktop", "Packaging");
    }

    private LinuxAppEntry At(string appImage) => new(appImage, AppDir, Data, _root + "/config");

    private static string? Key(LinuxAppEntry e, string key) => LinuxAppEntry.Value(File.ReadAllText(e.Entry), key);

    [Fact]
    public void TheFirstStartAddsTheEntryAndTheIcon()
    {
        var entry = At("/home/me/My Apps/coral.AppImage");
        entry.Write();

        Assert.EndsWith("coral.desktop", entry.Entry); // MPRIS's DesktopEntry is "coral"
        Assert.Equal("Coral", Key(entry, "Name"));
        Assert.Equal("Coral.Desktop", Key(entry, "StartupWMClass")); // the assembly's name, which Avalonia uses
        Assert.Equal(typeof(LinuxAppEntry).Assembly.GetName().Name, Key(entry, "StartupWMClass"));
        Assert.Equal("\"/home/me/My Apps/coral.AppImage\"", Key(entry, "Exec"));
        Assert.Equal("/home/me/My Apps/coral.AppImage", Key(entry, "TryExec"));
        Assert.Equal(LinuxAppEntry.Escaped(entry.Icon), Key(entry, "Icon"));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(entry.Icon));
        Assert.Empty(Directory.EnumerateFiles(_root, "*.coral-new", SearchOption.AllDirectories));
    }

    [Fact]
    public void ASecondStartChangesNothing()
    {
        At("/a/coral.AppImage").Write();
        var entry = At("/a/coral.AppImage");
        var then = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(entry.Entry, then);
        entry.Write();
        Assert.Equal(then, File.GetLastWriteTimeUtc(entry.Entry), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void AMovedAppImageChangesOnlyThePath()
    {
        var entry = At("/old place/coral.AppImage");
        entry.Write();
        // The user hid it and starts it with a variable of their own.
        var mine = File.ReadAllText(entry.Entry).Replace("Exec=\"", "Exec=env MY=1 \"").TrimEnd() + "\nNoDisplay=true\n";
        File.WriteAllText(entry.Entry, mine);
        entry.Write();
        Assert.Equal(mine, File.ReadAllText(entry.Entry));

        At("/new/coral.AppImage").Write();
        Assert.Equal(mine.Replace("/old place/", "/new/"), File.ReadAllText(entry.Entry));
    }

    [Fact]
    public void AnEntryCoralDidntWriteStays()
    {
        var entry = At("/a/coral.AppImage");
        Directory.CreateDirectory(Data + "/applications");
        File.WriteAllText(entry.Entry, "[Desktop Entry]\nName=Mine\n");
        entry.Write();
        Assert.Equal("[Desktop Entry]\nName=Mine\n", File.ReadAllText(entry.Entry));
        Assert.False(File.Exists(entry.Icon));
    }

    [Fact]
    public void AnotherToolsEntryForCoralIsEnough()
    {
        Directory.CreateDirectory(Data + "/applications");
        File.WriteAllText(Data + "/applications/appimagekit_1-Coral.desktop", "[Desktop Entry]\nName=Coral\nStartupWMClass=Coral.Desktop\n");
        var entry = At("/a/coral.AppImage");
        entry.Write();
        Assert.False(File.Exists(entry.Entry));
    }

    [Fact]
    public void ADeletedEntryStaysDeleted()
    {
        var entry = At("/a/coral.AppImage");
        entry.Write();
        File.Delete(entry.Entry);
        entry.Write();
        Assert.False(File.Exists(entry.Entry));
    }

    /// <summary>The spec: " ` $ \ escaped in the quotes, % doubled, then backslashes doubled as in every value.</summary>
    [Fact]
    public void ThePathIsQuotedForExec()
    {
        Assert.Equal("\"/a b/100%%.AppImage\"", LinuxAppEntry.Quoted("/a b/100%.AppImage"));
        Assert.Equal("""
            "/a\\$b\\"c\\\\d"
            """, LinuxAppEntry.Quoted("""/a$b"c\d"""));
    }

    [Fact]
    public void OnlyInsideAnAppImage()
    {
        var image = _root + "/coral.AppImage";
        File.WriteAllText(image, "");
        LinuxAppEntry? For(string? appImage, string? appDir, string app) =>
            LinuxAppEntry.For(n => n switch { "APPIMAGE" => appImage, "APPDIR" => appDir, "XDG_DATA_HOME" => null, _ => null }, app, "/home/me", _root);

        Assert.NotNull(For(image, "/tmp/.mount_x", "/tmp/.mount_x/usr/bin/"));
        Assert.Null(For(null, null, "/src/bin/Debug/"));
        // Started from another AppImage (a terminal, an editor): the variables are that one's.
        Assert.Null(For(image, "/tmp/.mount_x", "/src/bin/Debug/"));
        Assert.Null(For(image, "/tmp/.mount_x", "/tmp/.mount_xy/usr/bin/"));
        Assert.Null(For(_root + "/gone.AppImage", "/tmp/.mount_x", "/tmp/.mount_x/usr/bin/"));
    }
}
