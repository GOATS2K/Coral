using Avalonia.Platform.Storage;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

public class FolderPickerTests
{
    private readonly IStorageProvider _storage = Substitute.For<IStorageProvider>();

    /// <summary>Linux's GTK window, with a mistyped folder: Avalonia throws, and the app used to close.</summary>
    [Fact]
    public async Task AFolderThatDoesNotExistIsNoFolder()
    {
        _storage.OpenFolderPickerAsync(Arg.Any<FolderPickerOpenOptions>()).ThrowsAsync(new ArgumentException("Directory must exist"));
        Assert.Null(await FolderPicker.Pick(_storage, new FolderPickerOpenOptions()));
    }

    [Fact]
    public async Task CancelIsNoFolder()
    {
        _storage.OpenFolderPickerAsync(Arg.Any<FolderPickerOpenOptions>()).Returns([]);
        Assert.Null(await FolderPicker.Pick(_storage, new FolderPickerOpenOptions()));
    }

    [Fact]
    public async Task TheChosenFoldersPath()
    {
        var path = Path.GetTempPath();
        var folder = Substitute.For<IStorageFolder>();
        folder.Path.Returns(new Uri(path));
        _storage.OpenFolderPickerAsync(Arg.Any<FolderPickerOpenOptions>()).Returns([folder]);
        Assert.Equal(path, await FolderPicker.Pick(_storage, new FolderPickerOpenOptions()));
    }

    [Fact]
    public async Task SeveralFoldersForMusic()
    {
        var folders = new[] { "/srv/a", "/srv/b" }.Select(p =>
        {
            var folder = Substitute.For<IStorageFolder>();
            folder.Path.Returns(new Uri("file://" + p));
            return folder;
        }).ToList();
        _storage.OpenFolderPickerAsync(Arg.Is<FolderPickerOpenOptions>(o => o.AllowMultiple && o.Title == "Choose folders")).Returns(folders);
        Assert.Equal(folders.Select(f => f.Path.LocalPath), await FolderPicker.PickSeveral(_storage));
    }
}
