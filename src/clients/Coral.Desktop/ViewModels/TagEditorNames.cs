using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Services.Tagging;

namespace Coral.Desktop.ViewModels;

/// <summary>A file in the list of new names: the name it gets, and under it the one it has now, or why it keeps it.</summary>
/// <param name="Changes">False for a file that keeps its name: drawn in the secondary colour.</param>
/// <param name="Needs">The line under it says what is wrong: drawn in the error colour.</param>
/// <param name="Folder">The folder this file and those after it are in afterwards: drawn over the first of them, when files move.</param>
public sealed record NewNameLine(string Name, string Below, bool Changes, bool Needs = false, string? Folder = null);

/// <summary>A line under the template: what is wrong with it, or what to know before renaming.</summary>
public sealed record NameNote(string Text, bool Warning = false, bool Error = false);

/// <summary>Tag to filename: in place of the fields, a template and every file's new name before anything changes.</summary>
public sealed partial class TagEditorDialog
{
    private const string NotRenamed = "Coral could not rename the files.";

    /// <summary>Where a file is.</summary>
    private sealed record FilePlace(string Folder, string FileName);

    /// <summary>A file with the name the template gives it. Keeps: why its name stays.</summary>
    private sealed record Named(TagFile File, TagTemplate.WriteResult New, string? Keeps)
    {
        // A Mac's HFS+ drive spells "é" as "e" and an accent: that is the same name
        public bool Differs => New.Name.Normalize() != File.FileName.Normalize();
        /// <summary>The new folder, as the disk spells it once the server said so.</summary>
        public string NewFolder { get; init; } = New.Folder ?? File.Folder;
        /// <summary>Where the file is after the rename.</summary>
        public string Folder => Keeps is null ? NewFolder : File.Folder;
        public bool GoesElsewhere => Lower(NewFolder) != Lower(File.Folder);
        public bool Moves => Keeps is null && GoesElsewhere;
        public bool Changes => Keeps is null && (Differs || GoesElsewhere);
        public string Target => Lower($"{Folder}/{New.Name}");
        /// <summary>Windows and macOS ignore case.</summary>
        private static string Lower(string path) => path.Normalize().ToLowerInvariant();
    }

    /// <summary>The files as the server has them now: the names come from the saved tags, never from what is typed.</summary>
    private IReadOnlyList<TagFile> _onServer;
    /// <summary>False until the files are read since the pane opened, or since something renamed them.</summary>
    private bool _fresh;
    /// <summary>The names Rename sends: the ones on screen, once the server has checked them. Until then null.</summary>
    private IReadOnlyList<TrackNameDto>? _checked;
    /// <summary>The server's last answer: while the user types, its line about the move and its spelling of the folders stay.</summary>
    private NamesCheckDto? _answer;
    private CancellationTokenSource? _checking;
    private bool _renameRuns;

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
    private int _renameCount;

    public string RenameLabel => RenameCount == 0 ? "Rename" : $"Rename {ModelExtensions.Count(RenameCount, "file")}";

    /// <summary>A rename has no place to choose.</summary>
    public bool ShowsSaveTo => !IsSaving && !Renaming;

    /// <summary>Closing would lose what was typed. A tag save that runs has it already, a rename does not.</summary>
    public bool AsksBeforeClosing => HasChanges && (!Busy || _renameRuns);

    /// <summary>The shell's toast and dialog after a rename.</summary>
    public Action<TagsSaveResultDto>? Renamed { get; init; }

    /// <summary>Tag to filename: opens it, or goes back to the fields, as Back.</summary>
    [RelayCommand]
    private void ToggleRename()
    {
        if (Renaming)
        {
            Renaming = false;
            return;
        }
        if (Filling) DoneFill();
        Renaming = true;
        _fresh = false;
        var best = BestRename();
        if (RenameTemplate == best) TemplateChanged();
        else RenameTemplate = best;
    }

    partial void OnRenamingChanged(bool value)
    {
        if (value) return;
        Error = null;
        // A check nobody sees any more. A read that is due goes on: Fill from filename shows the names too
        if (_fresh) _checking?.Cancel();
    }

    /// <summary>The first template every file has the tags for: the recent ones first, then the ready-made ones.</summary>
    private string BestRename() =>
        RecentNames.Concat(ReadyNames.Select(r => r.Template))
            .FirstOrDefault(t => TagTemplate.WriteError(t) is null && Files.All(f => NewName(t, f).Empty.Count == 0)) ?? ReadyNames[0].Template;

    private static TagTemplate.WriteResult NewName(string template, TagFile f) => TagTemplate.Write(template, new TemplateFile(f.Tags, f.FileName));

    partial void OnRenameTemplateChanged(string value) => TemplateChanged();

    private void TemplateChanged()
    {
        Error = null;
        ShowNames();
        CheckNames().Forget();
    }

    /// <summary>Files got other names: they are read again, and the list when it is open.</summary>
    internal Task NamesChanged()
    {
        _fresh = false;
        return CheckNames();
    }

    /// <summary>A moment after the last key: reads the files if that is due, then asks the server about the names. Rename is off until the answer.</summary>
    private async Task CheckNames()
    {
        _checking?.Cancel();
        var mine = _checking = new CancellationTokenSource();
        SetChecked(null);
        try
        {
            await Task.Delay(Wait, mine.Token);
            if (!_fresh)
            {
                var files = await _api.ReadTags(Files.Select(f => f.Id).ToList(), mine.Token);
                if (mine.IsCancellationRequested) return;
                TakeNames(files);
            }
            if (!Renaming) return;
            var names = ShowNames();
            if (names.Count == 0) return;
            var check = await _api.CheckNames(names, mine.Token);
            if (mine.IsCancellationRequested) return;
            _answer = check;
            SetChecked(ShowNames(check.Problems));
        }
        catch (Exception e) when (!mine.IsCancellationRequested)
        {
            Guard.Log("check new file names", e);
            Error = Guard.DialogText(e, NotRenamed);
        }
    }

    private void SetChecked(IReadOnlyList<TrackNameDto>? names)
    {
        _checked = names;
        RenameCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The names and folders the files have now. The fields keep the tags and the stamps they were made from.</summary>
    private void TakeNames(IReadOnlyList<TrackTagsDto> tracks)
    {
        _onServer = tracks.Select(TagFile.From).ToList();
        _fresh = true;
        var names = _onServer.ToDictionary(f => f.Id, f => f.FileName);
        Files = Files.Select(f => f with { FileName = names.GetValueOrDefault(f.Id, f.FileName) }).ToList();
        OnPropertyChanged(nameof(Files));
        Fill();
    }

    /// <summary>Draws every file's new name, why a file keeps its name, and what is wrong with the template.</summary>
    /// <param name="problems">What the server said about these names, by track.</param>
    /// <returns>The files that get another name.</returns>
    private IReadOnlyList<TrackNameDto> ShowNames(IReadOnlyDictionary<string, NameProblem>? problems = null)
    {
        // A template that is wrong gives no names: "{}" would name an empty tag
        var error = TagTemplate.WriteError(RenameTemplate);
        var list = error is not null ? [] : _onServer.Select(f =>
        {
            var named = new Named(f, NewName(RenameTemplate, f), null);
            if (named.New.Folder is { } asked) named = named with { NewFolder = _answer?.Folders.GetValueOrDefault(asked) ?? asked };
            return named with { Keeps = WhyKept(named, problems) };
        }).ToList();
        var stuck = list.Count > 0 && list.All(x => x.New.Empty.Count > 0);
        if (list.Any(x => x.New.Empty.Count == 0 && x.New.Stem.Length == 0)) error = "The template gives no file name.";
        // Two tracks with one path are one file, in two music folders
        else if (list.Where(x => x.Keeps is null).DistinctBy(x => new FilePlace(x.File.Folder, x.File.FileName)).GroupBy(x => x.Target).Any(g => g.Count() > 1))
            error = "Some files would get the same name.";

        var names = error is not null ? [] : list.Where(x => x.Changes)
            .Select(x => new TrackNameDto { TrackId = x.File.Id, FileName = x.New.Name, Folder = x.Moves ? x.New.Folder : null }).ToList();
        var moving = error is not null ? [] : list.Where(x => x.Moves).ToList();
        var problem = error ?? (stuck ? $"{EmptyLine(list.SelectMany(x => x.New.Empty).Distinct().ToList())}. Fill in the tag first, or change the template." : null);
        List<NameNote> notes = [];
        if (problem is not null) notes.Add(new(problem, true, true));
        if (HasChanges) notes.Add(new("Your changes are not saved. New names use the saved tags.", true));
        if (moving.Count > 0) notes.Add(new(MoveLine(moving.Count, moving.Select(x => x.Folder).Distinct().Count(), _answer?.OldFolders ?? 0)));
        NameNotes = notes;
        var lines = error is not null ? [] : list.GroupBy(x => moving.Count > 0 ? x.Folder : null).SelectMany(folder => folder.Select((x, i) =>
            new NewNameLine(x.Keeps is null ? x.New.Name : x.File.FileName,
                stuck ? "Keeps its name" : x.Keeps ?? (x.Differs ? $"Now {x.File.FileName}" : "Same name"), x.Changes, x.Keeps is not null && !stuck,
                i > 0 || folder.Key is null ? null : folder.Key.Length == 0 ? "Music folder" : folder.Key))).ToList();
        // The answer to a check seldom changes a line: the list is drawn again only then
        if (!NewNames.SequenceEqual(lines)) NewNames = lines;
        RenameCount = names.Count;
        return names;
    }

    /// <summary>"The files move to this folder, with everything else in the old one."</summary>
    /// <param name="oldFolders">How many folders go whole.</param>
    private static string MoveLine(int files, int folders, int oldFolders)
    {
        var rest = oldFolders switch { 0 => "", 1 => ", with everything else in the old one", _ => ", with everything else in the old ones" };
        return $"{(files == 1 ? "The file moves" : "The files move")} to {(folders == 1 ? "this folder" : "these folders")}{rest}.";
    }

    private static string? WhyKept(Named x, IReadOnlyDictionary<string, NameProblem>? problems)
    {
        if (x.New.Empty.Count > 0) return EmptyLine(x.New.Empty);
        if (!(x.Differs || x.GoesElsewhere) || problems is null || !problems.TryGetValue(x.File.Id.ToString(), out var problem)) return null;
        return problem switch
        {
            NameProblem.Taken => $"Another file is named {x.New.Name}",
            NameProblem.Reserved => $"Windows cannot use the name {(x.New.Folder is null ? "" : x.New.Folder + "/")}{x.New.Name}",
            NameProblem.Unreachable => "Coral cannot reach the new folder",
            _ => "The new name is too long",
        };
    }

    /// <summary>"Album artist, year &amp; title are empty".</summary>
    internal static string EmptyLine(IReadOnlyList<string> keys)
    {
        var names = keys.Select(k => TagName(k).ToLowerInvariant()).ToList();
        var text = ModelExtensions.ArtistLine(names);
        return $"{char.ToUpperInvariant(text[0])}{text[1..]} {(names.Count == 1 ? "is" : "are")} empty";
    }

    private bool CanRename() => Renaming && !Busy && _checked is { Count: > 0 };

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task Rename()
    {
        var names = _checked!;
        _renameRuns = Busy = true;
        Error = null;
        using var stop = new CancellationTokenSource();
        ShowProgress(names.Count, stop.Token).Forget();
        try
        {
            var result = await _api.RenameFiles(names);
            Remember(RenameTemplate).Forget();
            // What was typed stays, ready for Save, over the files as they are now
            if (HasChanges)
            {
                Renaming = false;
                NamesChanged().Forget();
            }
            else _close();
            Renamed?.Invoke(result);
        }
        catch (Exception e)
        {
            Failed("rename files", e, NotRenamed);
            // Some may have their new names already, for example when the answer got lost
            NamesChanged().Forget();
        }
        finally
        {
            stop.Cancel();
            _renameRuns = Busy = false;
        }
    }
}
