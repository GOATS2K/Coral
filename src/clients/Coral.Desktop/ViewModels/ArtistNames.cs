using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Settings › Server › Manage artists (admins; spec 05aabd0, 483eb5f, 87deb81): Different spellings for the same artist
/// (Keep apart / Merge, then "+ Merge other artists…"); Frequent collaborators (Keep apart / Merge); Merged artists (the
/// latest 3, Show all) with Undo; the kept-apart pairs behind Show. Nothing changes until the admin chooses.
/// </summary>
public sealed partial class ArtistNamesPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public const int MergedShown = 3;

    public override string Heading => "Manage artists";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    public ObservableCollection<SpellingRow> Spellings { get; } = [];
    public ObservableCollection<TogetherRow> Together { get; } = [];
    public ObservableCollection<DoneRow> Merged { get; } = [];
    public ObservableCollection<DoneRow> KeptApart { get; } = [];

    private IReadOnlyList<ArtistNameRule> _merged = [];
    private IReadOnlyList<ArtistNameRule> _keptApart = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(MergedToggle))] private bool _showAllMerged;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(KeptApartToggle))] private bool _showKeptApart;

    public bool HasSuggestions => Spellings.Count > 0 || Together.Count > 0;
    public string Intro => HasSuggestions ? "Coral found artists you can merge." : "Coral checks your library for artists you can merge.";
    public bool HasSpellings => Spellings.Count > 0;
    public bool HasTogether => Together.Count > 0;
    public bool HasMerged => _merged.Count > 0;
    public bool HasKeptApart => _keptApart.Count > 0;
    public bool HasMergedSection => HasMerged || HasKeptApart;
    public bool HasMoreMerged => _merged.Count > MergedShown;
    public string KeptApartLine => $"{ModelExtensions.Count(_keptApart.Count, "group")} kept apart ·";
    public string KeptApartToggle => ShowKeptApart ? "Hide" : "Show";
    public string MergedToggle => ShowAllMerged ? "Show fewer" : $"Show all {_merged.Count}";

    protected override async Task Load() => Show(await Api.ArtistNames());

    internal void Show(ArtistNames names)
    {
        Spellings.Clear();
        foreach (var s in names.Spellings) Spellings.Add(new SpellingRow(s, this));
        Together.Clear();
        foreach (var t in names.Together) Together.Add(new TogetherRow(t, this));
        _merged = names.Done.Where(d => d.Kind != ArtistNameRuleKind.KeptApart).OrderByDescending(d => d.At).ToList();
        _keptApart = names.Done.Where(d => d.Kind == ArtistNameRuleKind.KeptApart).OrderByDescending(d => d.At).ToList();
        if (!HasMoreMerged) ShowAllMerged = false;
        if (!HasKeptApart) ShowKeptApart = false;
        Rows();
        foreach (var p in new[] { nameof(HasSuggestions), nameof(Intro), nameof(HasSpellings), nameof(HasTogether), nameof(HasMerged), nameof(HasKeptApart),
                     nameof(HasMergedSection), nameof(HasMoreMerged), nameof(KeptApartLine), nameof(KeptApartToggle), nameof(MergedToggle) })
            OnPropertyChanged(p);
    }

    private void Rows()
    {
        Merged.Clear();
        foreach (var d in ShowAllMerged ? _merged : _merged.Take(MergedShown)) Merged.Add(new DoneRow(d, this));
        KeptApart.Clear();
        if (ShowKeptApart) foreach (var d in _keptApart) KeptApart.Add(new DoneRow(d, this));
    }

    [RelayCommand]
    private void ToggleMerged()
    {
        ShowAllMerged = !ShowAllMerged;
        Rows();
    }

    [RelayCommand]
    private void ToggleKeptApart()
    {
        ShowKeptApart = !ShowKeptApart;
        Rows();
    }

    internal async Task Refresh()
    {
        try
        {
            Show(await Api.ArtistNames());
        }
        catch (CoralApiException e)
        {
            Shell.Failed(e);
        }
    }

    internal Task KeepApart(string suggestion, IEnumerable<string> names) => Shell.Guarded(async () =>
    {
        var rule = await Api.KeepApart(suggestion);
        await Refresh();
        Shell.ShowToast(new ToastViewModel(null, $"Kept apart: {string.Join(" · ", names)}",
            () => Shell.UndoArtistNameRule(ArtistNameRuleKind.KeptApart, rule, Refresh)));
    });

    internal void Merge(SpellingSuggestion s) => Shell.OpenMergeDialog(s.Artists, Refresh);

    internal void MakeOne(TogetherSuggestion? t) => Shell.Modal = new MakeOneArtistDialog(t, async (name, also) =>
    {
        var rule = await Api.MakeOneArtist(name, also);
        Shell.Modal = null;
        await Refresh();
        Shell.ShowToast(new ToastViewModel(null, $"{name} is one artist", () => Shell.UndoArtistNameRule(ArtistNameRuleKind.NeverSplit, rule, Refresh)));
    });

    /// <summary>"+ Merge other artists…": the wizard with nothing ticked.</summary>
    [RelayCommand] private void MergeOthers() => Shell.OpenMergeWizard(null, Refresh);

    /// <summary>"+ Make one artist…" (spec 5b206ef): the Make one artist dialog with an empty name.</summary>
    [RelayCommand] private void MakeOneByName() => MakeOne(null);

    internal Task Undo(ArtistNameRule rule) => Shell.Guarded(async () =>
    {
        await Api.RemoveArtistNameRule(rule.Kind, rule.Id);
        await Refresh();
    });
}

/// <summary>"L-Side · L-Side · L-side" over "5 releases".</summary>
public sealed partial class SpellingRow(SpellingSuggestion s, ArtistNamesPageViewModel page)
{
    private readonly IReadOnlyList<string> _names = s.Artists.OrderByDescending(a => a.ReleaseCount).Select(a => a.Name).ToList();
    public string Names => string.Join(" · ", _names);
    public string Detail { get; } = ModelExtensions.Count(s.Releases, "release");
    [RelayCommand] private Task KeepApart() => page.KeepApart(s.Id, _names);
    [RelayCommand] private void Merge() => page.Merge(s);
}

/// <summary>"Pola &amp; Bryson" over "Credited together on 84 tracks".</summary>
public sealed partial class TogetherRow(TogetherSuggestion t, ArtistNamesPageViewModel page)
{
    public string Name { get; } = t.Name;
    public string Detail { get; } = $"Credited together on {ModelExtensions.Count(t.Tracks, "track")}";
    [RelayCommand] private Task KeepApart() => page.KeepApart(t.Id, [t.Name]);
    [RelayCommand] private void Merge() => page.MakeOne(t);
}

/// <summary>
/// Merged artists: "DJ Marky" over "From Dj Marky · 5 Dec"; Kept apart: "DJ Marky · Dj Marky" over "5 Dec". Undo either way.
/// </summary>
public sealed partial class DoneRow(ArtistNameRule r, ArtistNamesPageViewModel page)
{
    public string Name { get; } = r.Kind == ArtistNameRuleKind.KeptApart ? string.Join(" · ", [r.Name, .. r.Also]) : r.Name;
    public string Detail { get; } = (r.Kind != ArtistNameRuleKind.KeptApart && r.Also.Count > 0 ? $"From {And(r.Also)} · " : "")
        + r.At.ToLocalTime().ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    [RelayCommand] private Task Undo() => page.Undo(r);

    /// <summary>"A", "A and B", "A, B and C".</summary>
    internal static string And(IReadOnlyList<string> names) =>
        names.Count <= 1 ? string.Join("", names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
}

/// <summary>A "Keep the name" radio row: the name and its release count.</summary>
public sealed partial class KeepNameOption(NamedArtist artist) : ObservableObject
{
    public NamedArtist Artist { get; } = artist;
    public string Name => Artist.Name;
    public string Releases => ModelExtensions.Count(Artist.ReleaseCount, "release");
    [ObservableProperty] private bool _selected;
}

/// <summary>
/// W19 Merge dialog: "Merge 3 artists", the Keep the name radios (most releases first, and selected), what happens,
/// Cancel / Merge.
/// </summary>
public sealed partial class MergeArtistsDialog : ObservableObject
{
    private readonly Func<NamedArtist, IReadOnlyList<NamedArtist>, Task> _confirm;

    public MergeArtistsDialog(IReadOnlyList<NamedArtist> artists, Func<NamedArtist, IReadOnlyList<NamedArtist>, Task> confirm)
    {
        _confirm = confirm;
        Options = artists.OrderByDescending(a => a.ReleaseCount).Select(a => new KeepNameOption(a)).ToList();
        Releases = artists.Sum(a => a.ReleaseCount);
        Choose(Options[0]);
    }

    public IReadOnlyList<KeepNameOption> Options { get; }
    public int Releases { get; }
    public string Title => $"Merge {Options.Count} artists";
    public KeepNameOption Kept => Options.First(o => o.Selected);
    public string Body => $"All {ModelExtensions.Count(Releases, "release")} will be under {Kept.Name}. Your music files aren’t changed, and you can unmerge in Settings.";

    [ObservableProperty] private string? _error;

    [RelayCommand]
    private void Choose(KeepNameOption option)
    {
        foreach (var o in Options) o.Selected = o == option;
        OnPropertyChanged(nameof(Kept));
        OnPropertyChanged(nameof(Body));
    }

    [RelayCommand]
    private async Task Confirm()
    {
        Error = null;
        try
        {
            await _confirm(Kept.Artist, Options.Where(o => !o.Selected).Select(o => o.Artist).ToList());
        }
        catch (CoralApiException e)
        {
            Error = e.Message;
        }
    }
}

/// <summary>
/// W19 Make one artist: "Make Pola &amp; Bryson one artist", the Name field (prefilled, editable), "Also merge" when the
/// duo has another spelling (checked), what happens, Cancel / Make one artist. Add a name… opens it empty.
/// </summary>
public sealed partial class MakeOneArtistDialog(TogetherSuggestion? suggestion, Func<string, IReadOnlyList<Guid>, Task> confirm) : ObservableObject
{
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] [NotifyPropertyChangedFor(nameof(Title), nameof(Body))]
    private string _name = suggestion?.Name ?? "";

    [ObservableProperty] private bool _alsoMerge = suggestion?.OtherSpelling is not null;
    [ObservableProperty] private string? _error;

    public string Title => Name.Trim() is { Length: > 0 } n ? $"Make {n} one artist" : "Make one artist";
    public bool HasOtherSpelling => suggestion?.OtherSpelling is not null;
    public string AlsoMergeLabel => suggestion?.OtherSpelling is { } o ? $"Also merge “{o.Name}”" : "";
    public string AlsoMergeDetail => suggestion?.OtherSpelling is { } o ? $"Same duo, spelled differently · {ModelExtensions.Count(o.ReleaseCount, "release")}" : "";

    public string Body
    {
        get
        {
            var n = Name.Trim();
            const string files = "Your music files aren’t changed.";
            if (suggestion is null) return n.Length > 0 ? $"Tags reading “{n}” stay one artist on every rescan. {files}" : files;
            var names = suggestion.Artists.Select(a => a.Name).ToList();
            var solo = names.Count switch
            {
                0 => "",
                1 => $" {names[0]} keeps their solo tracks.",
                _ => $" {string.Join(", ", names[..^1])} and {names[^1]} keep their solo tracks.",
            };
            return $"{ModelExtensions.Count(suggestion.Tracks, "track")} move to {n}, and tags reading “{suggestion.Name}” stay one artist on every rescan.{solo} {files}";
        }
    }

    public static string NoTags(string name) => $"No tracks have an artist tag containing “{name}”.";

    partial void OnNameChanged(string value) => Error = null;

    [RelayCommand] private void ToggleAlsoMerge() => AlsoMerge = !AlsoMerge;

    private bool CanConfirm() => !string.IsNullOrWhiteSpace(Name);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        Error = null;
        try
        {
            IReadOnlyList<Guid> also = AlsoMerge && suggestion?.OtherSpelling is { } o ? [o.Id] : [];
            await confirm(Name.Trim(), also);
        }
        catch (CoralApiException e)
        {
            // README aae6577: no tag contains the name, so nothing is saved. PROVISIONAL: the backend's 404 for it.
            Error = e.Status == System.Net.HttpStatusCode.NotFound ? NoTags(Name.Trim()) : e.Message;
        }
    }
}

/// <summary>A wizard search result: the tick, a person tile, the name and its release count.</summary>
public sealed partial class PickerArtist(NamedArtist artist) : ObservableObject
{
    public NamedArtist Artist { get; } = artist;
    public string Name => Artist.Name;
    public string Releases => ModelExtensions.Count(Artist.ReleaseCount, "release");
    [ObservableProperty] private bool _selected;
}

/// <summary>Step 3: "Iced Tea" over "2022 · Single · 1 track"; "KAYTRANADA → Kaytranada", or nothing under No change.</summary>
public sealed record PreviewRow(string Name, string Detail, string Change);

/// <summary>
/// The merge wizard (spec b4f24cd, boards WebMergeWizard1–3), one 520px dialog in three steps: tick the artists (search;
/// ticks survive new searches; Next needs two), choose the name to keep (most releases preselected), then review what
/// changes (the server's preview) and Merge.
/// </summary>
public sealed partial class MergeWizardDialog : ObservableObject
{
    public const int Limit = 8;

    private readonly Func<string, Task<IReadOnlyList<NamedArtist>>> _search;
    private readonly Func<NamedArtist, IReadOnlyList<NamedArtist>, Task<MergePreviewDto>> _previewOf;
    private readonly Func<NamedArtist, IReadOnlyList<NamedArtist>, Task> _merge;
    /// <summary>Ticked artists in the order they were ticked; kept across searches.</summary>
    private readonly List<NamedArtist> _ticked = [];
    private int _version;
    private Task _searching = Task.CompletedTask;

    public MergeWizardDialog(NamedArtist? ticked, Func<string, Task<IReadOnlyList<NamedArtist>>> search,
        Func<NamedArtist, IReadOnlyList<NamedArtist>, Task<MergePreviewDto>> preview, Func<NamedArtist, IReadOnlyList<NamedArtist>, Task> merge)
    {
        _search = search;
        _previewOf = preview;
        _merge = merge;
        if (ticked is not null)
        {
            _ticked.Add(ticked);
            Query = ticked.Name; // its spellings show at once, with it ticked
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoose), nameof(IsKeep), nameof(IsReview), nameof(StepLabel), nameof(Title), nameof(Lead))]
    private int _step = 1;

    public bool IsChoose => Step == 1;
    public bool IsKeep => Step == 2;
    public bool IsReview => Step == 3;
    public string StepLabel => $"Step {Step} of 3";
    public string Title => Step switch { 1 => "Choose artists to merge", 2 => "Choose the name to keep", _ => $"Merge into {Kept?.Name}" };
    public string Lead => Step switch
    {
        1 => "Search for artists. Tick the ones to merge.",
        2 => "The merged artist gets this name.",
        _ => Preview is { } p ? $"{p.ChangingCount} of {ModelExtensions.Count(p.TotalCount, "release")} will change artist." : "",
    };

    // MARK: Step 1

    [ObservableProperty] private string _query = "";
    public ObservableCollection<PickerArtist> Matches { get; } = [];
    public string Chosen => $"{ModelExtensions.Count(_ticked.Count, "artist")} chosen";
    public IReadOnlyList<NamedArtist> Ticked => _ticked;

    partial void OnQueryChanged(string value) => _searching = Search(++_version, value.Trim());

    private async Task Search(int version, string query)
    {
        IReadOnlyList<NamedArtist> found = [];
        if (query.Length > 0)
        {
            await Task.Delay(150);
            if (version != _version) return;
            try
            {
                found = await _search(query);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Not only CoralApiException: anything else left the task faulted with nobody looking, so no rows and no word.
                Console.Error.WriteLine($"[Coral] merge wizard: search \"{query}\" failed: {e.Message}");
            }
        }
        if (version != _version) return;
        Matches.Clear();
        foreach (var a in found.DistinctBy(a => a.Id).Take(Limit))
            Matches.Add(new PickerArtist(a) { Selected = _ticked.Any(t => t.Id == a.Id) });
    }

    /// <summary>Tests: wait for the newest query's results.</summary>
    internal Task Searched() => _searching;

    [RelayCommand]
    private void Tick(PickerArtist artist)
    {
        artist.Selected = !artist.Selected;
        _ticked.RemoveAll(t => t.Id == artist.Artist.Id);
        if (artist.Selected) _ticked.Add(artist.Artist);
        OnPropertyChanged(nameof(Chosen));
        NextCommand.NotifyCanExecuteChanged();
    }

    // MARK: Step 2

    public IReadOnlyList<KeepNameOption> Options { get; private set; } = [];
    public NamedArtist? Kept => Options.FirstOrDefault(o => o.Selected)?.Artist;

    [RelayCommand]
    private void Choose(KeepNameOption option)
    {
        foreach (var o in Options) o.Selected = o == option;
        OnPropertyChanged(nameof(Kept));
    }

    // MARK: Step 3

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lead))] private MergePreviewDto? _preview;
    /// <summary>Spec ff46920: the releases that change artist first, then the rest; each newest first.</summary>
    public ObservableCollection<PreviewRow> Changing { get; } = [];
    public ObservableCollection<PreviewRow> Unchanged { get; } = [];
    public bool HasChanging => Changing.Count > 0;
    public bool HasUnchanged => Unchanged.Count > 0;
    public string UnchangedLabel => $"No change · {Unchanged.Count}";
    [ObservableProperty] private string? _error;

    private bool CanNext() => Step switch { 1 => _ticked.Count >= 2, 2 => Kept is not null, _ => false };

    [RelayCommand(CanExecute = nameof(CanNext))]
    private async Task Next()
    {
        Error = null;
        if (Step == 1)
        {
            Options = _ticked.OrderByDescending(a => a.ReleaseCount).Select(a => new KeepNameOption(a)).ToList();
            Options[0].Selected = true;
            OnPropertyChanged(nameof(Options));
            OnPropertyChanged(nameof(Kept));
            Step = 2;
        }
        else if (Step == 2 && Kept is { } kept)
        {
            Preview = null;
            Changing.Clear();
            Unchanged.Clear();
            Step = 3;
            try
            {
                var p = await _previewOf(kept, Others(kept));
                foreach (var r in p.Releases) (r.Changes ? Changing : Unchanged).Add(Row(r, p.KeptName));
                Preview = p;
                OnPropertyChanged(nameof(HasChanging));
                OnPropertyChanged(nameof(HasUnchanged));
                OnPropertyChanged(nameof(UnchangedLabel));
            }
            catch (CoralApiException e)
            {
                Error = e.Message;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.Error.WriteLine($"[Coral] merge wizard: preview failed: {e}");
                Error = "Couldn’t load the releases.";
            }
        }
        NextCommand.NotifyCanExecuteChanged();
        MergeCommand.NotifyCanExecuteChanged();
    }

    private IReadOnlyList<NamedArtist> Others(NamedArtist kept) => _ticked.Where(t => t.Id != kept.Id).ToList();

    internal static PreviewRow Row(MergePreviewReleaseDto r, string kept)
    {
        var type = r.Type switch { AlbumType.EP or AlbumType.MiniAlbum => "EP", AlbumType.Single => "Single", AlbumType.Compilation => "Compilation", _ => "Album" };
        var detail = string.Join(" · ", new[] { r.ReleaseYear is > 0 ? r.ReleaseYear.ToString() : null, type, ModelExtensions.Count(r.TrackCount, "track") }.OfType<string>());
        return new PreviewRow(r.Name, detail, r.Changes ? $"{r.CurrentArtistName} → {kept}" : "");
    }

    [RelayCommand]
    private void Back()
    {
        Error = null;
        if (Step > 1) Step--;
        NextCommand.NotifyCanExecuteChanged();
        MergeCommand.NotifyCanExecuteChanged();
    }

    private bool CanMerge() => Step == 3 && Preview is not null && Kept is not null;

    [RelayCommand(CanExecute = nameof(CanMerge))]
    private async Task Merge()
    {
        Error = null;
        try
        {
            await _merge(Kept!, Others(Kept!));
        }
        catch (CoralApiException e)
        {
            Error = e.Message;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Console.Error.WriteLine($"[Coral] merge wizard: merge failed: {e}");
            Error = "Couldn’t merge these artists.";
        }
    }
}

public sealed partial class ShellViewModel
{
    /// <summary>W19: the signed-in user is the server's admin (Merge with… in artist menus).</summary>
    [ObservableProperty] private bool _isAdmin;

    /// <summary>The merge dialog for <paramref name="artists"/>; after merging, a toast with Undo.</summary>
    public void OpenMergeDialog(IReadOnlyList<NamedArtist> artists, Func<Task>? merged = null) =>
        Modal = new MergeArtistsDialog(artists, async (keep, others) =>
        {
            var rule = await Api!.MergeArtists(keep.Id, others.Select(o => o.Id).ToList());
            Modal = null;
            if (merged is not null) await merged();
            ShowToast(new ToastViewModel(null, $"Merged into {keep.Name}", () => UndoArtistNameRule(ArtistNameRuleKind.Merge, rule, merged)));
        });

    internal Task UndoArtistNameRule(ArtistNameRuleKind kind, Guid rule, Func<Task>? after) => Guarded(async () =>
    {
        await Api!.RemoveArtistNameRule(kind, rule);
        await ArtistsChanged(null, []);
        if (after is not null) await after();
    });

    /// <summary>
    /// After a merge or an undo, the open artist page shows the new releases (Windows QA: it kept "1 release" until reopened).
    /// A page for an artist merged away opens the kept artist instead; Artists reloads.
    /// </summary>
    internal async Task ArtistsChanged(NamedArtist? keep, IReadOnlyList<NamedArtist> gone)
    {
        switch (CurrentPage)
        {
            case ArtistPageViewModel p when keep is not null && gone.Any(g => g.Id == p.Id):
                OpenArtist(keep.Id, keep.Name);
                break;
            case ArtistPageViewModel or ArtistsPageViewModel or DiscographyPageViewModel:
                await CurrentPage.Reload();
                break;
        }
    }

    /// <summary>The merge wizard, with <paramref name="ticked"/> ticked (Merge with…) or nothing (Manage artists).</summary>
    public void OpenMergeWizard(NamedArtist? ticked, Func<Task>? merged)
    {
        Console.Error.WriteLine($"[Coral] merge wizard: opened{(ticked is null ? "" : $" with {ticked.Name}")}");
        Modal = new MergeWizardDialog(ticked,
            async q => (await Api!.SearchArtists(q, MergeWizardDialog.Limit)).Select(NamedArtist.From).ToList(),
            (keep, others) => Api!.MergePreview(keep.Id, others.Select(o => o.Id).ToList()),
            async (keep, others) =>
            {
                var rule = await Api!.MergeArtists(keep.Id, others.Select(o => o.Id).ToList());
                // Merged: the dialog closes and the toast with Undo shows whatever the reload after it does, so a failed
                // reload never reads as a failed merge (the wizard's error) with no way to undo.
                Modal = null;
                ShowToast(new ToastViewModel(null, $"Merged into {keep.Name}", () => UndoArtistNameRule(ArtistNameRuleKind.Merge, rule, merged)));
                try
                {
                    await ArtistsChanged(keep, others);
                    if (merged is not null) await merged();
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"[Coral] merge wizard: merged, but the reload failed: {e.Message}");
                }
            });
    }

    /// <summary>Merge with… (artist menus, admins): the wizard with that artist ticked.</summary>
    public Task MergeWith(ArtistTarget a) => Guarded(async () =>
    {
        // Its release count, for step 2's radios.
        var found = await Api!.SearchArtists(a.Name, MergeWizardDialog.Limit);
        var source = found.FirstOrDefault(x => x.Id == a.Id) is { } s ? NamedArtist.From(s) : new NamedArtist(a.Id, a.Name, 0);
        OpenMergeWizard(source, null);
    });

    internal MenuEntry MergeWithEntry(ArtistTarget a) => new("Merge with…", Icons.Merge, () => _ = MergeWith(a));
}
