using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Coral.Desktop.ViewModels;

/// <summary>A file in the list of new names: the name it gets, and under it the one it has now, or why it keeps it.</summary>
/// <param name="Changes">False for a file that keeps its name: drawn in the secondary colour.</param>
/// <param name="Needs">The line under it says what is wrong: drawn in the error colour.</param>
public sealed record NewNameLine(string Name, string Below, bool Changes, bool Needs = false);

/// <summary>A line under the template: what is wrong with it, or what to know before renaming.</summary>
public sealed record NameNote(string Text, bool Warning = false, bool Error = false);

/// <summary>Tag to filename: in place of the fields, a template and every file's new name before anything changes.</summary>
public sealed partial class TagEditorDialog
{
    /// <summary>Open: the list takes the place of the fields, which keep what was typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSaveTo))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(RenameCommand))]
    private bool _renaming;

    [ObservableProperty] private string _renameTemplate = "";
    [ObservableProperty] private IReadOnlyList<NameNote> _nameNotes = [];
    [ObservableProperty] private IReadOnlyList<NewNameLine> _newNames = [];

    /// <summary>How many files get another name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RenameLabel))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    private int _renameCount;

    public string RenameLabel => RenameCount == 0 ? "Rename" : $"Rename {Api.ModelExtensions.Count(RenameCount, "file")}";

    /// <summary>A rename has no place to choose.</summary>
    public bool ShowsSaveTo => !IsSaving && !Renaming;

    /// <summary>Tag to filename: opens it, or goes back to the fields, as Back.</summary>
    [RelayCommand]
    private void ToggleRename()
    {
        if (!Renaming && Filling) DoneFill();
        Renaming = !Renaming;
    }

    private bool CanRename() => Renaming && !Busy && RenameCount > 0;

    // The design only: the names and the rename come with the build (docs/plans/538-files-can-be-renamed-after-their-tags-in.md)
    [RelayCommand(CanExecute = nameof(CanRename))]
    private void Rename() { }
}
