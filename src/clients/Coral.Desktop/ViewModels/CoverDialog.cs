using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Coral.Desktop.ViewModels;

/// <summary>A picture picked for the cover, not saved yet.</summary>
public sealed record NewCover(Bitmap Picture, int Width, int Height, long Bytes)
{
    /// <summary>"1000 × 1000 · 276 KB".</summary>
    public string Details => $"{Width} × {Height} · {DownloadFormat.Size(Bytes)}";
}

/// <summary>
/// An album's cover, large, as Coral.Web's. Admins replace or remove it, always for the whole album. Opened from the
/// album page, or from the tag editor, which it goes back to.
/// </summary>
public sealed partial class CoverDialog(string title, Uri? cover, bool canEdit, bool offersFolder, string? wholeLine = null) : ObservableObject
{
    private const string Files = "Files", Folder = "Folder", OnlyCoral = "Only Coral";

    public string Title { get; } = title;
    /// <summary>The cover the album has; null without one.</summary>
    public Uri? Cover { get; } = cover;
    public bool CanEdit { get; } = canEdit;
    /// <summary>"This cover is for all 13 tracks.", when the tag editor has fewer of them open.</summary>
    public string? WholeLine { get; } = wholeLine;
    public bool HasWholeLine => WholeLine is not null;

    // MARK: What is new

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasChange), nameof(HasNew), nameof(ShownCover), nameof(HasShown), nameof(ReplaceLabel), nameof(CanRemove), nameof(ShowsPick), nameof(PictureName), nameof(Line), nameof(HasLine))]
    private NewCover? _new;

    /// <summary>The cover is to be removed.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasChange), nameof(ShownCover), nameof(HasShown), nameof(ReplaceLabel), nameof(CanRemove), nameof(ShowsPick), nameof(PictureName), nameof(Line), nameof(HasLine))]
    private bool _removed;

    /// <summary>What went wrong, in the place of the picture's size.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Line), nameof(HasLine), nameof(HasUnder))] private string? _problem;

    /// <summary>A picture is held over the window.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ReplaceLabel))] private bool _over;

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

    // MARK: Save to

    /// <summary>Each time the dialog opens it starts at Files.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SaveToChoices))] private string _saveTo = Files;

    /// <summary>Folder only when the album is alone in its folder.</summary>
    public IReadOnlyList<Choice> SaveToChoices =>
        new[] { Files, Folder, OnlyCoral }.Where(t => t != Folder || offersFolder).Select(t => new Choice(t, SaveTo == t, () => SaveTo = t)).ToList();
}
