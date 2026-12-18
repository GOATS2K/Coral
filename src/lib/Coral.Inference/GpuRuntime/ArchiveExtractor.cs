using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using SharpCompress.Compressors.Xz;

namespace Coral.Inference.GpuRuntime;

/// <summary>A file that doesn't match the pinned size or sha256.</summary>
public sealed class GpuChecksumException(string message) : Exception(message);

/// <summary>Takes the pinned files out of a downloaded archive, and only those, each checked by size and sha256.</summary>
public static class ArchiveExtractor
{
    public static async Task ExtractAsync(string archivePath, GpuArchive archive, string destination,
        CancellationToken cancellationToken)
    {
        var wanted = archive.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (archive.Format == "zip")
        {
            using var zip = ZipFile.OpenRead(archivePath);
            foreach (var entry in zip.Entries)
            {
                if (!wanted.TryGetValue(entry.FullName, out var file)) continue;
                await using var data = entry.Open();
                await WriteAsync(data, file, destination, cancellationToken);
                found.Add(file.Path);
            }
        }
        else if (archive.Format == "tar.xz")
        {
            await using var stream = File.OpenRead(archivePath);
            await using var xz = new XZStream(stream);
            await using var tar = new TarReader(xz);
            while (await tar.GetNextEntryAsync(cancellationToken: cancellationToken) is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                if (entry.DataStream == null || !wanted.TryGetValue(entry.Name, out var file)) continue;
                await WriteAsync(entry.DataStream, file, destination, cancellationToken);
                found.Add(file.Path);
            }
        }
        else
        {
            throw new InvalidDataException($"Unknown archive format {archive.Format}.");
        }

        var missing = archive.Files.Where(f => !found.Contains(f.Path)).Select(f => f.Path).ToList();
        if (missing.Count > 0)
            throw new GpuChecksumException($"{archive.Title}: the archive has no {string.Join(", ", missing)}.");
    }

    private static async Task WriteAsync(Stream data, GpuFile file, string destination, CancellationToken cancellationToken)
    {
        var path = Path.Combine(destination, file.Name);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        await using (var output = File.Create(path))
        {
            var buffer = new byte[1 << 20];
            int read;
            while ((read = await data.ReadAsync(buffer, cancellationToken)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                size += read;
            }
        }

        var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (size != file.Size || sha != file.Sha256)
            throw new GpuChecksumException($"{file.Name}: {size} bytes, sha256 {sha}. Pinned: {file.Size} bytes, sha256 {file.Sha256}.");
    }
}
