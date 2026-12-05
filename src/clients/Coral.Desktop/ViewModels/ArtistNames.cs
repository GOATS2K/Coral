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

    internal Task KeepApart(Guid suggestion) => Shell.Guarded(async () =>
    {
        await Api.KeepApart(suggestion);
        await Refresh();
    });

    internal void Merge(SpellingSuggestion s) => Shell.OpenMergeDialog(s.Artists, Refresh);

    internal void MakeOne(TogetherSuggestion? t) => Shell.Modal = new MakeOneArtistDialog(t, async (name, also) =>
    {
        var rule = await Api.MakeOneArtist(name, also, t?.Id);
        Shell.Modal = null;
        await Refresh();
        Shell.ShowToast(new ToastViewModel(null, $"{name} is one artist", () => Shell.UndoArtistNameRule(rule, Refresh)));
    });

    [RelayCommand] private void AddName() => MakeOne(null);

    internal Task Remove(Guid rule) => Shell.Guarded(async () =>
    {
        await Api.RemoveArtistNameRule(rule);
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
    [RelayCommand] private Task Remove() => page.Remove(r.Id);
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
/// W19 Merge with…: "Merge Kaytranada with…", a search field and up to 8 matching artists (the first selected); Next
/// opens the merge dialog for the two.
/// </summary>
public sealed partial class MergePickerDialog : ObservableObject
{
    public const int Limit = 8;
    private readonly NamedArtist _source;
    private readonly IReadOnlyList<NamedArtist> _all;
    private readonly Action<NamedArtist, NamedArtist> _next;

    public MergePickerDialog(NamedArtist source, IReadOnlyList<NamedArtist> all, Action<NamedArtist, NamedArtist> next)
    {
        _source = source;
        _all = all;
        _next = next;
    }

    public string Title => $"Merge {_source.Name} with…";
    public string Lead => $"Choose the artist that’s the same as {_source.Name}. You pick the name to keep next.";
    public ObservableCollection<PickerArtist> Matches { get; } = [];

    [ObservableProperty] private string _query = "";

    /// <summary>Names containing the query, those starting with it first, then by releases.</summary>
    internal static IEnumerable<NamedArtist> Match(IEnumerable<NamedArtist> all, string query, Guid except)
    {
        var q = query.Trim();
        if (q.Length == 0) return [];
        return all.Where(a => a.Id != except && a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(a => a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(a => a.ReleaseCount)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(Limit);
    }

    partial void OnQueryChanged(string value)
    {
        Matches.Clear();
        foreach (var a in Match(_all, value, _source.Id)) Matches.Add(new PickerArtist(a));
        if (Matches.Count > 0) Matches[0].Selected = true;
        NextCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Choose(PickerArtist artist)
    {
        foreach (var m in Matches) m.Selected = m == artist;
        NextCommand.NotifyCanExecuteChanged();
    }

    private bool CanNext() => Matches.Any(m => m.Selected);

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next() => _next(_source, Matches.First(m => m.Selected).Artist);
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
            ShowToast(new ToastViewModel(null, $"Merged into {keep.Name}", () => UndoArtistNameRule(rule, merged)));
        });

    internal Task UndoArtistNameRule(Guid rule, Func<Task>? after) => Guarded(async () =>
    {
        await Api!.RemoveArtistNameRule(rule);
        if (after is not null) await after();
    });

    /// <summary>W19 Merge with… (artist menus, admins): the picker over every artist, then the merge dialog.</summary>
    public Task MergeWith(ArtistTarget a) => Guarded(async () =>
    {
        var all = new List<NamedArtist>();
        for (var offset = 0; ; offset += 1000)
        {
            var page = await Api!.Artists(1000, offset);
            all.AddRange(page.Data.Select(x => new NamedArtist(x.Id, x.Name, x.ReleaseCount ?? 0)));
            if (page.Data.Count < 1000) break;
        }
        var source = all.FirstOrDefault(x => x.Id == a.Id) ?? new NamedArtist(a.Id, a.Name, 0);
        Modal = new MergePickerDialog(source, all, (s, other) => OpenMergeDialog([s, other],
            () => CurrentPage is ArtistsPageViewModel p ? p.Reload() : Task.CompletedTask));
    });

    internal MenuEntry MergeWithEntry(ArtistTarget a) => new("Merge with…", Icons.Merge, () => _ = MergeWith(a));
}
