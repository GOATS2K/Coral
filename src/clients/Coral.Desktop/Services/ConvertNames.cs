using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Services.Tagging;

namespace Coral.Desktop.Services;

/// <summary>A track's new file: its folder in the chosen one ("2026 - Low", or empty) and its name. Problem: why it gets none.</summary>
public sealed record ConvertName(ConvertTrackDto Track, string Folder, string Name, string? Problem = null)
{
    public string FolderIn(string root) => Path.Combine([root, .. Folder.Split('/', StringSplitOptions.RemoveEmptyEntries)]);
    public string PathIn(string root) => Path.Combine(FolderIn(root), Name);
}

/// <summary>Names the new files with a preset's template, before anything is written. They fit FAT32 and exFAT, on every system.</summary>
internal static partial class ConvertNames
{
    /// <summary>What Windows keeps for itself, alone or before a type: CON, nul.mp3.</summary>
    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?= *(\.|$))", RegexOptions.IgnoreCase)]
    private static partial Regex Reserved();

    /// <summary>FAT32 counts letters, Linux bytes: 255 bytes fit both.</summary>
    private const int LongestName = 255;

    /// <summary>What is wrong with a template, whatever the track; null when it can name files.</summary>
    public static string? TemplateError(string template) =>
        TagTemplate.WriteError(template) ?? (TagTemplate.GivesFileName(template) ? null : "The template gives no file name.");

    /// <summary>One name per track, in their order. The first of two with the same name gets it.</summary>
    public static IReadOnlyList<ConvertName> For(ConvertPreset preset, IReadOnlyList<ConvertTrackDto> tracks)
    {
        var taken = new HashSet<string>();
        return tracks.Select(track =>
        {
            ConvertName Refused(string why) => new(track, "", "", why);
            if (!track.Readable) return Refused("Coral can’t read this file");
            var written = TagTemplate.Write(preset.Template, new TemplateFile(track.Tags, track.FileName));
            if (written.Empty.Count > 0) return Refused(TagEditorDialog.EmptyLine(written.Empty));
            var type = track.Lossy && preset.CopyLossy ? Path.GetExtension(track.FileName).ToLowerInvariant() : preset.FileType;
            var name = new ConvertName(track, string.Join('/', written.Folder?.Split('/').Select(f => Fits(f, "")) ?? []), Fits(written.Stem, TagTemplate.Clean(type)));
            return taken.Add(Same($"{name.Folder}/{name.Name}")) ? name : Refused("Another track has this name");
        }).ToList();
    }

    /// <summary>What two names have in common when a stick or Windows takes them for one: case and Unicode form. Accents count.</summary>
    public static string Same(string name) => name.Normalize().ToUpperInvariant();

    private static string Fits(string stem, string type)
    {
        stem = Reserved().Replace(stem, "$1_");
        if (Encoding.UTF8.GetByteCount(stem + type) <= LongestName) return stem + type;
        // Whole characters only, also an emoji of several
        var cut = new StringBuilder();
        var bytes = Encoding.UTF8.GetByteCount(type);
        for (var letters = StringInfo.GetTextElementEnumerator(stem); letters.MoveNext() && (bytes += Encoding.UTF8.GetByteCount(letters.GetTextElement())) <= LongestName;)
            cut.Append(letters.GetTextElement());
        return cut.ToString().TrimEnd('.', ' ') + type;
    }
}
