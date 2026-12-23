using System.Text;

namespace Coral.Desktop.Services;

/// <summary>
/// Linux: the AppImage adds itself to the user's app list, so the dock, Alt+Tab, the app list and the media controls
/// show "Coral" and its icon. An AppImage installs nothing by itself, and those places look the window
/// (StartupWMClass) and MPRIS's DesktopEntry ("coral") up in coral.desktop.
/// <para>
/// The entry has a line with the AppImage's path (<see cref="Marker"/>). A coral.desktop without that line is not
/// ours and is never touched. While the path is right, the file is left as it is, so the user's own edits (and "hide")
/// stay. After a move only the path changes. Deleted by the user, it isn't made again (<see cref="AddedFile"/>).
/// TryExec hides the entry once the AppImage is gone.
/// </para>
/// </summary>
/// <param name="appImage">The AppImage file. Velopack replaces it in place, so an update keeps the path.</param>
/// <param name="appDir">Where the AppImage is mounted: has coral.desktop and coral.png.</param>
/// <param name="dataHome">$XDG_DATA_HOME.</param>
/// <param name="appData">Coral's own folder, for the note that the entry was added.</param>
internal sealed class LinuxAppEntry(string appImage, string appDir, string dataHome, string appData)
{
    public const string Marker = "X-Coral-AppImage";
    /// <summary>In Coral's data folder once the entry was added.</summary>
    public const string AddedFile = "linux-app-entry";
    private const string WindowClass = "StartupWMClass=Coral.Desktop";

    private string Applications => Path.Combine(dataHome, "applications");
    internal string Entry => Path.Combine(Applications, "coral.desktop");
    internal string Icon => Path.Combine(dataHome, "icons", "hicolor", "256x256", "apps", "coral.png");
    private string Added => Path.Combine(appData, AddedFile);

    /// <summary>At the start, before the window shows. A failure is logged and changes nothing else.</summary>
    public static void Update()
    {
        if (!OperatingSystem.IsLinux() || AppData.Override is not null) return;
        try
        {
            For(Environment.GetEnvironmentVariable, AppContext.BaseDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), AppData.Root)?.Write();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] app list: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Null unless this process runs from an AppImage. APPIMAGE alone doesn't say so: a program started from another
    /// AppImage inherits it, so the app must also be inside APPDIR.
    /// </summary>
    internal static LinuxAppEntry? For(Func<string, string?> env, string app, string home, string appData)
    {
        if (env("APPIMAGE") is not { Length: > 0 } image || env("APPDIR") is not { Length: > 0 } dir) return null;
        if (!Path.IsPathRooted(image) || !File.Exists(image)) return null;
        if (!app.StartsWith(dir.TrimEnd('/') + "/", StringComparison.Ordinal)) return null;
        var data = env("XDG_DATA_HOME") is { Length: > 0 } x && Path.IsPathRooted(x) ? x : Path.Combine(home, ".local", "share");
        return new LinuxAppEntry(image, dir, data, appData);
    }

    /// <summary>Adds or repairs the entry and its icon. Does nothing when both are right.</summary>
    internal void Write()
    {
        var old = File.Exists(Entry) ? File.ReadAllText(Entry) : null;
        if (old is null && (File.Exists(Added) || AddedByAnother())) return;
        if (old is not null && Value(old, Marker) is null) return;

        if (!File.Exists(Icon)) Save(Icon, File.ReadAllBytes(Path.Combine(appDir, "coral.png")));
        var text = old is null ? New(File.ReadAllText(Path.Combine(appDir, "coral.desktop"))) : Moved(old);
        if (text != old)
        {
            Save(Entry, Encoding.UTF8.GetBytes(text));
            Console.Error.WriteLine($"[Coral] app list: {(old is null ? "added Coral" : "updated Coral's path")} ({Entry})");
        }
        if (!File.Exists(Added)) Save(Added, Encoding.UTF8.GetBytes(Entry + "\n"));
    }

    /// <summary>A tool that manages AppImages (or the user) already added Coral under another name.</summary>
    private bool AddedByAnother() =>
        Directory.Exists(Applications)
        && Directory.EnumerateFiles(Applications, "*.desktop").Any(f => File.ReadLines(f).Any(l => l.Trim() == WindowClass));

    /// <summary>The package's own coral.desktop, with this AppImage and this icon.</summary>
    private string New(string template) =>
        Set(Set(Set(Set(template, "Exec", Quoted(appImage)), "TryExec", Escaped(appImage)), "Icon", Escaped(Icon)), Marker, Escaped(appImage));

    /// <summary>
    /// The user's file with the new path in place of the old one. An Exec the user rewrote keeps what they added
    /// around the path.
    /// </summary>
    private string Moved(string text)
    {
        var before = Value(text, Marker)!;
        if (before == Escaped(appImage)) return text;
        var exec = Value(text, "Exec") ?? "";
        var was = Quoted(Unescaped(before));
        text = Set(text, "Exec", exec.Contains(was, StringComparison.Ordinal) ? exec.Replace(was, Quoted(appImage)) : Quoted(appImage));
        return Set(Set(text, "TryExec", Escaped(appImage)), Marker, Escaped(appImage));
    }

    // MARK: The desktop entry format

    /// <summary>A key's raw value in the [Desktop Entry] group, or null.</summary>
    internal static string? Value(string text, string key)
    {
        var lines = text.Split('\n');
        var at = Line(lines, key);
        return at < 0 ? null : lines[at][(lines[at].IndexOf('=') + 1)..].Trim();
    }

    private static string Set(string text, string key, string value)
    {
        var lines = text.Split('\n').ToList();
        var at = Line(lines, key);
        if (at >= 0) lines[at] = $"{key}={value}";
        else lines.Insert(lines.FindIndex(l => l.Trim() == "[Desktop Entry]") + 1, $"{key}={value}");
        return string.Join('\n', lines);
    }

    /// <summary>The key's line in [Desktop Entry]; a later group ([Desktop Action …]) has its own Exec.</summary>
    private static int Line(IReadOnlyList<string> lines, string key)
    {
        var inside = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('[')) inside = line == "[Desktop Entry]";
            else if (inside && line.IndexOf('=') is > 0 and var eq && line[..eq].TrimEnd() == key) return i;
        }
        return -1;
    }

    /// <summary>A string value: backslash and line breaks are escaped.</summary>
    internal static string Escaped(string s) => s.Replace(@"\", @"\\").Replace("\n", @"\n").Replace("\r", @"\r").Replace("\t", @"\t");

    private static string Unescaped(string s)
    {
        var result = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length) { result.Append(s[i]); continue; }
            var c = s[++i];
            result.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 's' => ' ', _ => c });
        }
        return result.ToString();
    }

    /// <summary>
    /// An Exec argument: in quotes, with " ` $ \ escaped and % doubled, then escaped again as every string value is.
    /// </summary>
    internal static string Quoted(string path)
    {
        var argument = new StringBuilder("\"");
        foreach (var c in path)
        {
            if (c is '"' or '`' or '$' or '\\') argument.Append('\\');
            argument.Append(c == '%' ? "%%" : c.ToString());
        }
        return Escaped(argument.Append('"').ToString());
    }

    /// <summary>Written beside the file and moved over it, so nobody reads half a file.</summary>
    private static void Save(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".coral-new";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}
