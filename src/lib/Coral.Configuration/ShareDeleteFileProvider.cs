using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace Coral.Configuration;

/// <summary>
/// A <see cref="PhysicalFileProvider"/> whose files open with <see cref="FileShare.Delete"/>. config.json is replaced
/// by a rename (<see cref="ApplicationConfiguration.WriteOwnerOnly"/>); on Windows that rename fails while any reader
/// has the file open without FileShare.Delete, and the configuration's own reader opens it without. Its file info is
/// its own type, so FileConfigurationProvider reads through <see cref="IFileInfo.CreateReadStream"/>.
/// </summary>
public sealed class ShareDeleteFileProvider(string root) : IFileProvider, IDisposable
{
    private readonly PhysicalFileProvider _physical = new(root);

    public IFileInfo GetFileInfo(string subpath) => new ShareDeleteFileInfo(_physical.GetFileInfo(subpath));

    public IDirectoryContents GetDirectoryContents(string subpath) => _physical.GetDirectoryContents(subpath);

    public IChangeToken Watch(string filter) => _physical.Watch(filter);

    public void Dispose() => _physical.Dispose();

    private sealed class ShareDeleteFileInfo(IFileInfo inner) : IFileInfo
    {
        public bool Exists => inner.Exists;
        public long Length => inner.Length;
        public string? PhysicalPath => inner.PhysicalPath;
        public string Name => inner.Name;
        public DateTimeOffset LastModified => inner.LastModified;
        public bool IsDirectory => inner.IsDirectory;

        public Stream CreateReadStream() => inner.PhysicalPath is { } path
            ? ApplicationConfiguration.OpenForRead(path)
            : inner.CreateReadStream();
    }
}
