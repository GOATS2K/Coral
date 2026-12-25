using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>A dialog that can be over another one: closing it goes back to that one.</summary>
public interface IDialogOver
{
    object? Back { get; }
}

/// <summary>A picture picked for the cover, not saved yet: as it shows, and its file's bytes.</summary>
public sealed record NewCover(Bitmap Picture, byte[] File)
{
    /// <summary>"1000 × 1000 · 276 KB".</summary>
    public string Details => $"{Picture.PixelSize.Width} × {Picture.PixelSize.Height} · {DownloadFormat.Size(File.Length)}";
}

/// <summary>
/// An album's cover, large, as Coral.Web's. Admins replace or remove it, always for the whole album. Opened from the
/// album page, or from the tag editor, which it goes back to.
/// </summary>
public sealed partial class CoverDialog(ShellViewModel shell, Guid albumId, string title, Uri? cover, bool canEdit, string? wholeLine = null)
    : ObservableObject, IDialogOver
{
    /// <summary>The largest picture the server takes.</summary>
    internal const int MaxBytes = 15 * 1024 * 1024;

    public Guid AlbumId { get; } = albumId;
    public string Title { get; } = title;
    /// <summary>The cover the album has; null without one.</summary>
    public Uri? Cover { get; } = cover;
    public bool CanEdit { get; } = canEdit;
    /// <summary>"This cover is for all 13 tracks.", when the tag editor has fewer of them open.</summary>
    public string? WholeLine { get; } = wholeLine;
    public bool HasWholeLine => WholeLine is not null;
    public object? Back { get; set; }

    // MARK: What is new

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasChange), nameof(HasNew), nameof(ShownCover), nameof(HasShown), nameof(ReplaceLabel), nameof(CanRemove), nameof(ShowsPick), nameof(PictureName), nameof(Line), nameof(HasLine))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private NewCover? _new;

    /// <summary>The cover is to be removed.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasChange), nameof(ShownCover), nameof(HasShown), nameof(ReplaceLabel), nameof(CanRemove), nameof(ShowsPick), nameof(PictureName), nameof(Line), nameof(HasLine))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _removed;

    /// <summary>What went wrong, in the place of the picture's size.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Line), nameof(HasLine), nameof(HasUnder))] private string? _problem;

    /// <summary>A picture is held over the window.</summary>
    [ObservableProperty] private bool _over;

    public bool HasNew => New is not null;
    public bool HasChange => HasNew || Removed;
    public Uri? ShownCover => Removed ? null : Cover;
    public bool HasShown => HasNew || ShownCover is not null;
    public string ReplaceLabel => HasShown ? "Replace" : "Add cover";
    public string PictureName => HasShown ? "Replace the cover" : "Add a cover";
    /// <summary>Replace and Remove; what is new takes their place.</summary>
    public bool ShowsPick => CanEdit && !HasChange;
    public bool CanRemove => ShowsPick && HasShown;
    public string? Line => Problem ?? New?.Details ?? (Removed ? "The cover will be removed." : null);
    public bool HasLine => Line is not null;
    /// <summary>The row under the picture. Who can only look sees it for a problem alone.</summary>
    public bool HasUnder => CanEdit || HasLine;

    [RelayCommand]
    private void Remove()
    {
        Problem = null;
        Removed = true;
    }

    [RelayCommand]
    private void Undo()
    {
        Problem = null;
        New = null;
        Removed = false;
    }

    /// <summary>A picture can be picked, dropped or pasted now.</summary>
    public bool CanPick => CanEdit && !Busy;

    /// <summary>A picked, dropped or pasted file is the new cover, or the dialog says why it can't be.</summary>
    /// <param name="open">The file; null when the user picked none.</param>
    public Task Take(Func<Task<Stream?>> open) => Guard.Run(async () =>
    {
        await using var file = await open();
        if (file is null || !CanPick) return;
        if (file.Length > MaxBytes)
        {
            Problem = "This picture is too large.";
            return;
        }
        var bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes);
        Bitmap picture;
        try
        {
            picture = await Task.Run(() => new Bitmap(new MemoryStream(bytes)));
        }
        catch (Exception e)
        {
            Guard.Log("read a picture", e);
            Problem = "This file is not a picture.";
            return;
        }
        if (!CanPick) return;
        Undo();
        New = new NewCover(picture, bytes);
    }, "open a picture", e => Problem = Guard.Text(e));

    // MARK: Save to

    /// <summary>Each time the dialog opens it starts at Files.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SaveToChoices))] private CoverTarget _saveTo;

    /// <summary>The album is alone in its folder, so Folder is offered.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SaveToChoices))] private bool _offersFolder;

    public IReadOnlyList<Choice> SaveToChoices => Enum.GetValues<CoverTarget>().Where(t => t != CoverTarget.Folder || OffersFolder)
        .Select(t => new Choice(t == CoverTarget.Coral ? "Only Coral" : t.ToString(), SaveTo == t, () => SaveTo = t)).ToList();

    // MARK: Save

    /// <summary>The cover is being saved: the dialog waits for the answer.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanPick))] [NotifyCanExecuteChangedFor(nameof(SaveCommand))] private bool _busy;

    private bool CanSave => HasChange && !Busy;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        Busy = true;
        Problem = null;
        await Guard.Run(() => shell.SaveCover(this), "save the cover", e => Problem = e is CoralApiException ? e.Message : "Coral could not save the cover.");
        Busy = false;
    }
}

public sealed partial class ShellViewModel
{
    /// <summary>The album page's cover: a click, or a picture dropped on it.</summary>
    public void OpenCover(AlbumDto album, Func<Task<Stream?>>? dropped = null)
    {
        var dialog = CoverOf(album);
        Modal = dialog;
        if (dropped is not null) dialog.Take(dropped).Forget();
    }

    /// <summary>The tag editor's cover, for the whole album its files are from. Closing it goes back to the editor.</summary>
    private Task OpenCover(TagEditorDialog editor, Guid albumId) => Guarded(async () =>
    {
        CoverDialog dialog;
        try
        {
            var album = await Api!.Album(albumId);
            dialog = CoverOf(album, album.Tracks.Count > editor.Files.Count ? $"This cover is for all {album.Tracks.Count} tracks." : null);
        }
        catch (Exception e)
        {
            Guard.Log("open the cover", e);
            dialog = new CoverDialog(this, albumId, editor.Files[0].Value("album") is { Length: > 0 } name ? name : editor.Title, editor.Cover, canEdit: false)
            {
                Problem = e is CoralApiException ? e.Message : "Coral could not open the cover.",
            };
        }
        if (Modal != editor) return;
        dialog.Back = editor;
        Modal = dialog;
    });

    private CoverDialog CoverOf(AlbumDto album, string? wholeLine = null)
    {
        var admin = IsAdmin && !Offline;
        var dialog = new CoverDialog(this, album.Id, album.Name, album.Artworks is null ? null : AlbumArt(album.Id, "Original"), admin, admin ? wholeLine : null);
        if (admin) AskForFolder().Forget();
        return dialog;

        async Task AskForFolder() => dialog.OffersFolder = (await Api!.AlbumCover(album.Id)).Folder;
    }

    internal async Task SaveCover(CoverDialog cover)
    {
        var api = Api!;
        var picture = cover.New?.File;
        var result = await api.SaveAlbumCover(cover.AlbumId, picture, cover.SaveTo);
        if (Modal == cover) Modal = cover.Back;
        TagsSaved(result, only => api.SaveAlbumCover(cover.AlbumId, picture, CoverTarget.Coral, only, result.SaveId), null, cover.AlbumId);
    }

    // MARK: Covers that changed

    /// <summary>How often each album's cover changed: a part of its address, so that no picture kept in memory is shown for it.</summary>
    private readonly Dictionary<Guid, int> _coverChanges = [];
    /// <summary>The cover each album had when its page loaded last.</summary>
    private readonly Dictionary<Guid, string?> _coversSeen = [];

    /// <summary>An album's cover changed: the system's media controls show it again.</summary>
    internal event Action? CoverChanged;

    /// <summary>An album page loaded: its cover may have changed in another app.</summary>
    internal void CoverSeen(AlbumDto album)
    {
        var now = album.Artworks?.Original;
        if (_coversSeen.TryGetValue(album.Id, out var before) && before != now) ShowNewCover(album.Id);
        _coversSeen[album.Id] = now;
    }

    /// <summary>The album's cover is read again by the player, the tag editor and every page that loads from now on.</summary>
    private void ShowNewCover(Guid album)
    {
        _coverChanges[album] = _coverChanges.GetValueOrDefault(album) + 1;
        _coversSeen.Remove(album);
        _lastAlbum = null;
        OnPlayerChanged();
        var dialog = Modal;
        while (dialog is IDialogOver { Back: { } back }) dialog = back;
        if (dialog is TagEditorDialog editor && editor.AlbumId == album) editor.Cover = AlbumArt(album, "Original");
        CoverChanged?.Invoke();
    }
}
