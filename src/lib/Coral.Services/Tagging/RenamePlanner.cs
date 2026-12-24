using System.Text;

namespace Coral.Services.Tagging;

/// <summary>One file to rename: where it is, the music folder it is in, and its tags as Coral shows them.</summary>
public record RenameSource(Guid TrackId, string Path, string LibraryRoot, IReadOnlyDictionary<string, string> Tags);

/// <summary>What a template makes of one file.</summary>
/// <param name="Name">The new file name, with the old extension.</param>
/// <param name="Folder">The template's folder part ("Artist - Album (2020)"), empty without "/".</param>
/// <param name="Target">The new full path; the old one when the file keeps its name.</param>
/// <param name="Blocked">A tag outside brackets is empty: the file keeps its name.</param>
/// <param name="Needs">Those tags, in capitals.</param>
/// <param name="From">The file's path now.</param>
public record RenameResult(Guid TrackId, string From, string Now, string Name, string Folder, string Target, bool Blocked,
    IReadOnlyList<string> Needs, bool Moves, bool Changes);

/// <param name="Error">The one line that refuses the whole rename, or null.</param>
public record RenamePlan(IReadOnlyList<RenameResult> Results, string? Error)
{
    public int Count => Error == null ? Results.Count(r => r.Changes) : 0;
}

/// <summary>
/// File names (and folders) from a template, for a preview and for the rename. Never overwrites: a blank name, two
/// files with one name, or a name a file already in the folder has, refuses the whole rename. A "/" in the template
/// gives folders: they take the place of the file's last folders (one level renames the album's folder in its place),
/// and never reach above the music folder.
/// </summary>
public static class RenamePlanner
{
    public const string NoName = "The template gives no file name.";
    public const string SameName = "Some files would get the same name.";

    /// <summary>"Windows cannot use CON as a name." Refused on every system: a music folder can be shared with Windows.</summary>
    public static string ReservedName(string name) => $"Windows cannot use {name} as a name.";

    /// <summary>Windows and macOS ignore case in names; Linux doesn't.</summary>
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private const int MaxNameBytes = 255;

    public static RenamePlan Plan(string template, IReadOnlyList<RenameSource> files)
    {
        var results = new List<RenameResult>();
        string? error = null;
        var blank = false;
        foreach (var file in files)
        {
            var now = Path.GetFileName(file.Path);
            var result = TagTemplate.Format(template, new TemplateFile(file.Tags, now));
            error ??= result.Error;
            if (result.Error != null)
            {
                results.Add(new RenameResult(file.TrackId, file.Path, now, now, "", file.Path, true, [], false, false));
                continue;
            }

            var text = result.Text;
            var cut = text.LastIndexOf('/');
            var folderParts = cut < 0 ? [] : text[..cut].Split('/').Select(Clean).ToArray();
            var extension = Path.GetExtension(now);
            var stem = Clean(cut < 0 ? text : text[(cut + 1)..]);
            var blocked = result.Empty.Count > 0;
            if (!blocked && (stem.Length == 0 || folderParts.Any(p => p.Length == 0)))
                blank = true;
            if (!blocked && folderParts.Append(stem).FirstOrDefault(IsReserved) is { } reserved)
                error ??= ReservedName(reserved.Split('.')[0].Trim());

            var name = Fit(stem, extension);
            var currentFolder = Path.GetDirectoryName(file.Path)!;
            var target = blocked ? file.Path : Path.Combine(NewFolder(currentFolder, file.LibraryRoot, folderParts), name);
            var moves = !blocked && !PathComparer.Equals(Path.GetDirectoryName(target), currentFolder);
            var changes = !blocked && target != file.Path;
            results.Add(new RenameResult(file.TrackId, file.Path, now, name, string.Join('/', folderParts), target, blocked, result.Empty, moves, changes));
        }

        error ??= blank ? NoName : null;
        if (error == null)
        {
            var targets = results.Select(r => r.Target).ToList();
            var sources = new HashSet<string>(files.Select(f => f.Path), PathComparer);
            // Two files of the rename on one name, or a name a file outside it already has
            if (targets.Distinct(PathComparer).Count() < targets.Count
                || results.Any(r => r.Changes && !PathComparer.Equals(r.Target, r.From) && File.Exists(r.Target) && !sources.Contains(r.Target)))
                error = SameName;
            // A rename that swaps names within the batch (a → b, b → a) would need a step between; refused too
            else if (results.Any(r => r.Changes && sources.Contains(r.Target) && !PathComparer.Equals(r.Target, r.From)))
                error = SameName;
        }
        return new RenamePlan(results, error);
    }

    /// <summary>The folders the template names, in place of the file's last ones, never above the music folder.</summary>
    private static string NewFolder(string current, string root, string[] parts)
    {
        if (parts.Length == 0)
            return current;
        var relative = Path.GetRelativePath(root, current);
        var levels = relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var keep = Math.Max(0, levels.Length - parts.Length);
        return Path.Combine([root, .. levels.Take(keep), .. parts]);
    }

    /// <summary>
    /// A name part as a file system takes it: characters a name can't have become "-" (also in the template's own
    /// text, so "C:" can't name a drive; tabs and other control characters, which Windows refuses), no spaces at its
    /// ends, no dots at its end (Windows drops those).
    /// </summary>
    private static string Clean(string part) =>
        System.Text.RegularExpressions.Regex.Replace(part, @"[\\:*?""<>|\x00-\x1f]", "-").Trim().TrimEnd('.', ' ');

    /// <summary>
    /// A name Windows keeps for devices (CON, PRN, AUX, NUL, COM1 to COM9, LPT1 to LPT9), in any case and with any
    /// extension: "nul.flac" is the device too.
    /// </summary>
    public static bool IsReserved(string part) =>
        System.Text.RegularExpressions.Regex.IsMatch(part.Split('.')[0].Trim(), @"^(CON|PRN|AUX|NUL|COM[0-9\u00b9\u00b2\u00b3]|LPT[0-9\u00b9\u00b2\u00b3])$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The name, cut so that it and its extension fit in 255 bytes.</summary>
    private static string Fit(string stem, string extension)
    {
        var room = MaxNameBytes - Encoding.UTF8.GetByteCount(extension);
        while (Encoding.UTF8.GetByteCount(stem) > room)
            stem = stem[..^1];
        return Clean(stem) + extension;
    }

    /// <summary>
    /// Whether a path is inside the folder, after resolving ".." and every link or junction on the way: a link that
    /// leads out of the music folder is outside, so nothing is written through it.
    /// </summary>
    public static bool IsInside(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
            return false;
        var full = RealPath(path);
        var folder = Path.TrimEndingDirectorySeparator(RealPath(root)) + Path.DirectorySeparatorChar;
        return full.StartsWith(folder, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path with each link or junction on it replaced by where it leads (parts that don't exist stay).</summary>
    public static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.Exists && info.LinkTarget != null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                current = Path.GetFullPath(target.FullName);
        }
        return current;
    }
}
