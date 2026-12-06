using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// W19 Settings › Server › Artist names (admins): Same name, different spelling (Keep apart / Merge…); Often credited
/// together (Keep apart / Make one artist…, and Add a name…); Done (Unmerge / Split again). Nothing changes until the
/// admin chooses.
/// </summary>
public sealed partial class ArtistNamesPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Artist names";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    public ObservableCollection<SpellingRow> Spellings { get; } = [];
    public ObservableCollection<TogetherRow> Together { get; } = [];
    public ObservableCollection<DoneRow> Done { get; } = [];

    public string SpellingsHeader => $"Same name, different spelling · {Spellings.Count}";
    public string TogetherHeader => $"Often credited together · {Together.Count}";
    public bool HasSpellings => Spellings.Count > 0;
    public bool HasTogether => Together.Count > 0;
    public bool HasDone => Done.Count > 0;

    protected override async Task Load() => Show(await Api.ArtistNames());

    internal void Show(ArtistNames names)
    {
        Spellings.Clear();
        foreach (var s in names.Spellings) Spellings.Add(new SpellingRow(s, this));
        Together.Clear();
        foreach (var t in names.Together) Together.Add(new TogetherRow(t, this));
        Done.Clear();
        foreach (var d in names.Done.OrderByDescending(d => d.At)) Done.Add(new DoneRow(d, this));
        foreach (var p in new[] { nameof(SpellingsHeader), nameof(TogetherHeader), nameof(HasSpellings), nameof(HasTogether), nameof(HasDone) })
            OnPropertyChanged(p);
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

    internal Task KeepApart(string suggestion) => Shell.Guarded(async () =>
    {
        await Api.KeepApart(suggestion);
        await Refresh();
    });

    internal void Merge(SpellingSuggestion s) => Shell.OpenMergeDialog(s.Artists, Refresh);

    internal void MakeOne(TogetherSuggestion? t) => Shell.Modal = new MakeOneArtistDialog(t, async (name, also) =>
    {
        var rule = await Api.MakeOneArtist(name, also);
        Shell.Modal = null;
        await Refresh();
        Shell.ShowToast(new ToastViewModel(null, $"{name} is one artist", () => Shell.UndoArtistNameRule(ArtistNameRuleKind.NeverSplit, rule, Refresh)));
    });

    [RelayCommand] private void AddName() => MakeOne(null);

    internal Task Remove(ArtistNameRule rule) => Shell.Guarded(async () =>
    {
        await Api.RemoveArtistNameRule(rule.Kind, rule.Id);
        await Refresh();
    });
}

/// <summary>"L-Side · L-Side · L-side" over "3 names · 5 releases".</summary>
public sealed partial class SpellingRow(SpellingSuggestion s, ArtistNamesPageViewModel page)
{
    public string Names { get; } = string.Join(" · ", s.Artists.OrderByDescending(a => a.ReleaseCount).Select(a => a.Name));
    public string Detail { get; } = $"{ModelExtensions.Count(s.Artists.Count, "name")} · {ModelExtensions.Count(s.Releases, "release")}";
    [RelayCommand] private Task KeepApart() => page.KeepApart(s.Id);
    [RelayCommand] private void Merge() => page.Merge(s);
}

/// <summary>"Pola &amp; Bryson" over "Credited together on 84 tracks · Also tagged Pola and Bryson".</summary>
public sealed partial class TogetherRow(TogetherSuggestion t, ArtistNamesPageViewModel page)
{
    public string Name { get; } = t.Name;
    public string Detail { get; } = $"Credited together on {ModelExtensions.Count(t.Tracks, "track")}"
        + (t.OtherSpelling is { } o ? $" · Also tagged {o.Name}" : "");
    [RelayCommand] private Task KeepApart() => page.KeepApart(t.Id);
    [RelayCommand] private void MakeOne() => page.MakeOne(t);
}

/// <summary>"DJ Marky" over "Merged · Also: Dj Marky · 5 Dec" (Unmerge), or "One artist, never split · 5 Dec" (Split again).</summary>
public sealed partial class DoneRow(ArtistNameRule r, ArtistNamesPageViewModel page)
{
    public string Name { get; } = r.Name;
    public string Detail { get; } = (r.Kind == ArtistNameRuleKind.Merge
        ? $"Merged · Also: {string.Join(", ", r.Also)}"
        : "One artist, never split") + $" · {r.At.ToLocalTime():d MMM}";
    public string Action { get; } = r.Kind == ArtistNameRuleKind.Merge ? "Unmerge" : "Split again";
    [RelayCommand] private Task Remove() => page.Remove(r);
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

/// <summary>A picker result: a person tile, the name and its release count.</summary>
public sealed partial class PickerArtist(NamedArtist artist) : ObservableObject
{
    public NamedArtist Artist { get; } = artist;
    public string Name => Artist.Name;
    public string Releases => ModelExtensions.Count(Artist.ReleaseCount, "release");
    [ObservableProperty] private bool _selected;
}

/// <summary>
/// W19 Merge with…: "Merge Kaytranada with…", a search field and up to 8 matching artists from the server (a name or a
/// merged-away spelling; the first selected); Next opens the merge dialog for the two.
/// </summary>
public sealed partial class MergePickerDialog(NamedArtist source, Func<string, Task<IReadOnlyList<NamedArtist>>> search, Action<NamedArtist, NamedArtist> next)
    : ObservableObject
{
    public const int Limit = 8;
    private int _version;

    public string Title => $"Merge {source.Name} with…";
    public string Lead => $"Choose the artist that’s the same as {source.Name}. You pick the name to keep next.";
    public ObservableCollection<PickerArtist> Matches { get; } = [];

    [ObservableProperty] private string _query = "";

    private Task _searching = Task.CompletedTask;

    partial void OnQueryChanged(string value) => _searching = Search(++_version, value.Trim());

    /// <summary>The newest query's results only; the artist being merged is never among them.</summary>
    internal async Task Search(int version, string query)
    {
        IReadOnlyList<NamedArtist> found = [];
        if (query.Length > 0)
        {
            await Task.Delay(150);
            if (version != _version) return;
            try
            {
                found = await search(query);
            }
            catch (CoralApiException e)
            {
                Console.Error.WriteLine($"[Coral] merge search: {e.Message}");
            }
        }
        if (version != _version) return;
        // Nothing is chosen for the user (Web design, 2026-12-06): Next waits for a pick, which survives more typing.
        var picked = Matches.FirstOrDefault(m => m.Selected)?.Artist.Id;
        var rows = found.Where(a => a.Id != source.Id).DistinctBy(a => a.Id).Take(Limit)
            .Select(a => new PickerArtist(a) { Selected = a.Id == picked }).ToList();
        Matches.Clear();
        foreach (var row in rows) Matches.Add(row);
        NextCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Tests: wait for the newest query's results (not a second search of it).</summary>
    internal Task Searched() => _searching;

    [RelayCommand]
    private void Choose(PickerArtist artist)
    {
        foreach (var m in Matches) m.Selected = m == artist;
        NextCommand.NotifyCanExecuteChanged();
    }

    private bool CanNext() => Matches.Any(m => m.Selected);

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next() => next(source, Matches.First(m => m.Selected).Artist);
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
        if (after is not null) await after();
    });

    /// <summary>W19 Merge with… (artist menus, admins): the picker, then the merge dialog.</summary>
    public Task MergeWith(ArtistTarget a) => Guarded(async () =>
    {
        // The source's release count, for the merge dialog's radios.
        var found = await Api!.SearchArtists(a.Name, MergePickerDialog.Limit + 1);
        var source = found.FirstOrDefault(x => x.Id == a.Id) is { } s ? NamedArtist.From(s) : new NamedArtist(a.Id, a.Name, 0);
        Modal = new MergePickerDialog(source,
            async q => (await Api!.SearchArtists(q, MergePickerDialog.Limit + 1)).Select(NamedArtist.From).ToList(),
            (s, other) => OpenMergeDialog([s, other], () => CurrentPage is ArtistsPageViewModel p ? p.Reload() : Task.CompletedTask));
    });

    internal MenuEntry MergeWithEntry(ArtistTarget a) => new("Merge with…", Icons.Merge, () => _ = MergeWith(a));
}
