using System.Security.Cryptography;
using Coral.Configuration;
using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>The pictures chosen as covers, in the data folder, each under its hash. Always a JPEG or a PNG.</summary>
public static class CoverStore
{
    /// <summary>A FLAC picture block holds 16 MB.</summary>
    public const int MaxBytes = 15 * 1024 * 1024;
    public const string NotAPicture = "This file is not a picture.";
    public const string TooLarge = "This picture is too large.";

    private static string Folder => Path.Join(ApplicationConfiguration.AppData, "Covers");

    public static string PathOf(string name) => Path.Join(Folder, Path.GetFileName(name));

    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>Keeps a picture and returns its name. JPEG and PNG stay byte for byte; other types become a JPEG, which every player reads.</summary>
    /// <exception cref="ArgumentException">It is no whole picture, or too large.</exception>
    public static string Add(byte[] picture)
    {
        if (picture.Length > MaxBytes)
            throw new ArgumentException(TooLarge);
        if (ArtworkImage.Unavailable is { } problem)
            throw new TagEditException(problem);
        if (!ArtworkImage.DecodesCompletely(picture))
            throw new ArgumentException(NotAPicture);
        Directory.CreateDirectory(Folder);
        picture = AsJpegOrPng(picture);
        var name = Hash(picture) + (IsPng(picture) ? ".png" : ".jpg");
        File.WriteAllBytes(PathOf(name), picture);
        return name;
    }

    public static bool IsPng(byte[] picture) => picture.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]);

    /// <summary>JPEG and PNG byte for byte; any other type as a JPEG.</summary>
    public static byte[] AsJpegOrPng(byte[] picture)
    {
        if (IsPng(picture) || picture.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]))
            return picture;
        Directory.CreateDirectory(Folder);
        var converted = PathOf($"{Guid.NewGuid():N}.jpg");
        ArtworkImage.SaveAsJpeg(picture, converted);
        picture = File.ReadAllBytes(converted);
        File.Delete(converted);
        return picture;
    }

    /// <summary>A save's changes for the file: the cover's row value becomes the picture itself.</summary>
    internal static TagChanges Changes(Dictionary<string, string?> tags)
    {
        if (!tags.TryGetValue(TagKeys.Cover, out var value))
            return new TagChanges(tags);
        var text = tags.Where(t => t.Key != TagKeys.Cover).ToDictionary();
        if (CoverRows.Picture(value!) is not { } name)
            return new TagChanges(text, new CoverChange(null));
        var path = PathOf(name);
        var (width, height) = ArtworkImage.Dimensions(path);
        return new TagChanges(text, new CoverChange(new FilePicture(3, name.EndsWith(".png") ? "image/png" : "image/jpeg", "",
            File.ReadAllBytes(path), width, height)));
    }

    /// <summary>
    /// Deletes the pictures no row (a waiting write is one too) and no undo record names. Not while a record is unfinished
    /// or can't be read: it may need one.
    /// </summary>
    public static async Task Prune(CoralDbContext context, TagUndoStore undo, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(Folder) || undo.HasUnfinished())
            return;
        var rows = await context.TagOverrides.Where(o => o.Key == TagKeys.Cover).Select(o => o.Value)
            .Union(context.RememberedTagOverrides.Where(o => o.Key == TagKeys.Cover).Select(o => o.Value)).ToListAsync(cancellationToken);
        var needed = undo.All().SelectMany(r => r.Record.Overrides).Where(o => o.Key == TagKeys.Cover).Select(o => o.Value).Concat(rows)
            .OfType<string>().Select(CoverRows.Picture).ToHashSet();
        foreach (var file in Directory.EnumerateFiles(Folder).Where(f => !needed.Contains(Path.GetFileName(f))))
            File.Delete(file);
    }
}
