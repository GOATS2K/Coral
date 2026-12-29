using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Services.Tagging;

namespace Coral.Desktop.ViewModels;

/// <summary>A cell of a <c>SpanGrid</c>: how many of its columns it takes, 0 for the whole width.</summary>
public interface IGridCell
{
    int Span { get; }
}

/// <summary>One file as the editor works on it: its tags by Coral's key (only those with a value), and what the server said about it.</summary>
public sealed record TagFile(Guid Id, string FileName, string Stamp, IReadOnlyDictionary<string, string> Tags, IReadOnlyList<string> AppData)
{
    public string Value(string key) => Tags.GetValueOrDefault(key) ?? "";

    /// <summary>How many values the file stores for a tag (several frames, or two names): their values are joined.</summary>
    public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();
    public string Folder { get; init; } = "";
    public string Stem => Path.GetFileNameWithoutExtension(FileName);

    public static TagFile From(TrackTagsDto t) => new(t.TrackId, t.FileName, t.Stamp,
        t.Tags.Where(x => x.Value is not null).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Last().Value!),
        t.AppData.Select(a => a.Name).ToList())
    {
        Folder = t.Folder,
        Counts = t.Tags.Where(x => x.Count > 1).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Max(x => x.Count)),
    };
}

/// <summary>A segment of a segmented control: Save to, Case.</summary>
public sealed partial class Choice(string label, bool on, Action pick)
{
    public string Label { get; } = label;
    public bool On { get; } = on;
    [RelayCommand] private void Pick() => pick();
}

/// <summary>A tag every scan stores: its key, its name in the editor, and its span of 12 columns (0: the whole width).</summary>
public sealed record KnownTag(string Key, string Label, int Span);

/// <summary>A ready-made template and its name in the Templates menu.</summary>
public sealed record ReadyTemplate(string Label, string Template);

/// <summary>A segment of Case.</summary>
public sealed record CaseOption(TagCase Case, string Label);

/// <summary>A guest or a remixer Coral reads from the artist and the title: a small square pill at the artist field's end.</summary>
public sealed record CreditPill(string Role, string Name);

/// <summary>
/// One tag field, for all files (<see cref="FileId"/> null) or for one file's row. <see cref="Was"/> is the value the
/// files share, null when they differ ("Different values"). Untouched, <see cref="Edited"/> is null and nothing changes.
/// </summary>
public sealed partial class TagField : ObservableObject, IGridCell
{
    private readonly Action _changed;

    public TagField(string key, string label, int span, string? was, Guid? fileId, bool data, Action changed)
    {
        Key = key;
        Label = label;
        Was = was;
        FileId = fileId;
        IsData = data;
        IsLong = TagEditorDialog.IsLong(was);
        Span = span;
        _changed = changed;
    }

    public string Key { get; }
    public string Label { get; }

    /// <summary>A field the files store several times: "Label · 2 values". Kept as stored unless edited.</summary>
    public int Values { get; init; } = 1;
    /// <summary>The whole name of an M4A's own tag, shown on hover.</summary>
    public string? NameTip => TagEditorDialog.IsFreeform(Key) ? Key : null;
    public string Heading => Values > 1 ? $"{Label} · {Values} values" : Label;
    public int Span { get; }
    public string? Was { get; }
    public Guid? FileId { get; }
    /// <summary>Another app's data (Serato's markers): shown, never changed.</summary>
    public bool IsData { get; }
    /// <summary>Lyrics or a long comment: a field of several lines.</summary>
    public bool IsLong { get; }
    public string? DataTip => IsData ? TagEditorDialog.DataLine : null;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Text), nameof(Changed))] private string? _edited;

    /// <summary>A field for all files whose filenames gave each its own value: the values by file.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Text), nameof(Changed), nameof(Watermark))] private IReadOnlyDictionary<Guid, string>? _own;

    public string Text
    {
        get => Own is not null ? "" : Edited ?? Was ?? "";
        set
        {
            if (IsData || value == Text) return;
            _typed = true;
            Own = null;
            Edited = value;
            _changed();
        }
    }

    /// <summary>Changed, not saved yet: a light edge and a light name.</summary>
    public bool Changed => Own is not null || (Edited is not null && Edited != Was);

    public string Watermark => Was is null || Own is not null ? "Different values" : "";

    // Fill from filename: what was typed before it opened, and whether the user typed here since (that stays)
    private string? _before;
    private IReadOnlyDictionary<Guid, string>? _ownBefore;
    private bool _typed;

    public void StartFill() => (_before, _ownBefore, _typed) = (Edited, Own, false);

    /// <summary>The filenames' value, or each file's own; neither: what was typed before.</summary>
    public void Fill(string? value, IReadOnlyDictionary<Guid, string>? own = null)
    {
        if (_typed || IsData) return;
        var none = value is null && own is null;
        Own = none ? _ownBefore : own;
        Edited = none ? _before : value;
    }

    /// <summary>The artist field's guests and remixers.</summary>
    public ObservableCollection<CreditPill> Credits { get; } = [];
}

/// <summary>Compilation: a checkbox, half ticked when the files differ.</summary>
public sealed partial class CompilationField : ObservableObject, IGridCell
{
    private readonly bool _was;
    private readonly bool _mixed;
    private readonly Action _changed;

    public CompilationField(IReadOnlyList<TagFile> files, Action changed)
    {
        var values = files.Select(f => f.Value("compilation") is "1" || f.Value("compilation").Equals("true", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        _mixed = values.Count > 1;
        _was = !_mixed && values.FirstOrDefault();
        _changed = changed;
    }

    public int Span => 3;

    /// <summary>"1" or "", once clicked.</summary>
    public string? Edited { get; private set; }

    public bool On => Edited is null ? _was : Edited == "1";
    public bool Mixed => Edited is null && _mixed;

    [RelayCommand]
    private void Toggle()
    {
        Edited = On && !Mixed ? "" : "1";
        OnPropertyChanged(nameof(On));
        OnPropertyChanged(nameof(Mixed));
        _changed();
    }
}

/// <summary>A tag added with Add tag: its name and value.</summary>
public sealed partial class NewTag(Action changed) : ObservableObject, IGridCell
{
    public int Span => 2;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _value = "";
    partial void OnNameChanged(string value) => changed();
    partial void OnValueChanged(string value) => changed();
}

/// <summary>While Fill from filename is open: a file's name after find and replace, and whether the template misses it. Null when closed.</summary>
public sealed partial class FileLine : ObservableObject
{
    [ObservableProperty] private string? _text;
    [ObservableProperty] private bool _miss;
}

/// <summary>A row of the track table (several files): #, Title, Artist, Key, BPM, ISRC, and its filename under them.</summary>
public sealed record TrackTagRow(Guid FileId, TagField Number, TagField Title, TagField Artist, TagField Key, TagField Bpm, TagField Isrc, FileLine File);

/// <summary>What a template read from a file's name.</summary>
public sealed record NameRead(TagFile File, TagTemplate.ReadResult Result);

/// <summary>Find and Replace with: one row each.</summary>
public sealed partial class SwapRow(Action changed) : ObservableObject
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ReplaceWatermark), nameof(FindIsSpace))] private string _find = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ReplaceIsSpace))] private string _replace = "";
    [ObservableProperty] private bool _isLast;
    public string ReplaceWatermark => Find.Length > 0 ? "Nothing" : "";
    /// <summary>Only spaces: the field would look empty, so it says "Space".</summary>
    public bool FindIsSpace => IsSpace(Find);
    public bool ReplaceIsSpace => IsSpace(Replace);
    private static bool IsSpace(string text) => text.Length > 0 && text.All(c => c == ' ');
    partial void OnFindChanged(string value) => changed();
    partial void OnReplaceChanged(string value) => changed();
}

/// <summary>
/// The tag editor (admins): one dialog with every tag, and Fill from filename over them, as Coral.Web's.
/// Every save goes to the server, which writes the files safely or keeps the change only in Coral.
/// </summary>
public sealed partial class TagEditorDialog : ObservableObject
{
    internal const string DataLine = "Data of another app, for example Serato";
    internal const int OtherSpan = 1;
    internal static TimeSpan Wait { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Every tag a scan stores: each always has its place, also when it is empty. Its span of 12 columns, 0 the whole width.</summary>
    internal static readonly IReadOnlyList<KnownTag> Known =
    [
        new("title", "Title", 0), new("artist", "Artist", 0), new("album", "Album", 6), new("album_artist", "Album artist", 6), new("date", "Year", 2),
        new("genre", "Genre", 4), new("label", "Label", 3), new("catalognumber", "Catalogue number", 3), new("track", "Track number", 2),
        new("tracktotal", "Total tracks", 2), new("disc", "Disc number", 2), new("disctotal", "Total discs", 2), new("initialkey", "Key", 2),
        new("bpm", "BPM", 2), new("isrc", "ISRC", 3), new("upc", "UPC", 3), new("compilation", "Compilation", 3), new("comment", "Comment", 0),
    ];

    /// <summary>A tag's name in the editor. An M4A's own tags come as "----:com.example:mood": the last part is the name.</summary>
    internal static string TagName(string key) => Known.FirstOrDefault(k => k.Key == key)?.Label ?? (IsFreeform(key) ? key[(key.LastIndexOf(':') + 1)..] : key).ToUpperInvariant();

    internal static bool IsFreeform(string key) => key.StartsWith("----:", StringComparison.Ordinal);

    /// <summary>Names people use for the fields a file stores under another key.</summary>
    private static readonly Dictionary<string, string> Aliases = new() { ["albumartist"] = "album_artist", ["year"] = "date", ["tracknumber"] = "track", ["discnumber"] = "disc", ["key"] = "initialkey" };

    /// <summary>The field's key for a tag as people write it: ALBUMARTIST is album_artist.</summary>
    internal static string KeyOf(string name) => Aliases.GetValueOrDefault(name.ToLowerInvariant()) ?? name.ToLowerInvariant();

    /// <summary>Tags other apps keep for themselves: DJ software's markers, or values that are not text.</summary>
    private static readonly string[] AppDataPrefixes = ["serato_", "----:com.serato.", "traktor", "rekordbox", "engine_"];

    private static bool IsAppData(string key, IReadOnlyList<TagFile> files) =>
        AppDataPrefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || files.Any(f => f.Value(key).Any(c => c is < '\u0009' or (> '\u000d' and < '\u0020')));

    /// <summary>Data another app keeps in a tag (Serato's cue points): "application/…" as base64.</summary>
    private static bool IsDataValue(string? v) => v is not null && v.Trim().StartsWith("YXBwbGljYXRpb24v", StringComparison.Ordinal);

    internal static bool IsLong(string? v) => v is not null && (v.Length > 80 || v.Contains('\n'));

    /// <summary>Ready-made templates, and the user's own recent ones first.</summary>
    internal static readonly IReadOnlyList<ReadyTemplate> ReadyNames =
    [
        new("Number, artist, title", "{track} - {artist} - {title}"),
        new("Artist and title", "{artist} - {title}"),
        new("Number and title", "{track} - {title}"),
    ];

    /// <summary>For Tag to filename only, as are the user's recent ones with a folder: Fill from filename reads the file's name alone.</summary>
    private static readonly ReadyTemplate AlbumFolder = new("Album folder", "{albumartist}/{year} - {album}/{track} - {title}");

    private IEnumerable<string> RecentToRead => RecentNames.Where(t => !TagTemplate.HasFolder(t));

    private static readonly CaseOption[] Cases =
        [new(TagCase.Keep, "As is"), new(TagCase.Title, "Title Case"), new(TagCase.Sentence, "Sentence case"), new(TagCase.Lower, "lower"), new(TagCase.Upper, "UPPER")];

    private readonly ICoralApi _api;
    private readonly Action _close;
    private readonly Action<TagsSaveResultDto, Func<IReadOnlyList<Guid>, Task<TagsSaveResultDto>>> _saved;

    public TagEditorDialog(ICoralApi api, string title, Uri? cover, IReadOnlyList<TrackTagsDto> tracks, TagEditorSettingsDto settings,
        Action close, Action<TagsSaveResultDto, Func<IReadOnlyList<Guid>, Task<TagsSaveResultDto>>> saved)
    {
        _api = api;
        _close = close;
        _saved = saved;
        Title = title;
        _cover = cover;
        Files = _onServer = tracks.Select(TagFile.From).ToList();
        RecentNames = settings.RecentNameTemplates;
        _saveTo = settings.SaveTo == SaveTarget.Coral ? SaveTarget.Coral : SaveTarget.Files;
        Compilation = new CompilationField(Files, Changed);
        BuildTags();
        Swaps.Add(new SwapRow(SwapsChanged) { IsLast = true });
    }

    /// <summary>What the user changed: closing the editor then asks first.</summary>
    public bool HasChanges => TagChanges().Count > 0 || _added.Any(n => n.Name.Trim().Length > 0 || n.Value.Length > 0);

    public string Title { get; }
    [ObservableProperty] private Uri? _cover;
    /// <summary>The album the files are from, whose cover a click opens; null when they are from several.</summary>
    public Guid? AlbumId { get; init; }
    public bool OneAlbum => AlbumId is not null;
    public Func<Task>? ShowCover { get; init; }
    [RelayCommand] private Task OpenCover() => ShowCover?.Invoke() ?? Task.CompletedTask;
    public IReadOnlyList<TagFile> Files { get; private set; }
    public bool Single => Files.Count == 1;
    public bool Many => !Single;
    public IReadOnlyList<string> RecentNames { get; }

    /// <summary>"Album artist · 12 files": the artist when the files share one.</summary>
    public string Sub
    {
        get
        {
            var artists = Files.Select(f => f.Value("album_artist") is { Length: > 0 } a ? a : f.Value("artist")).Distinct().ToList();
            return string.Join(" · ", new[] { artists.Count == 1 ? artists[0] : "", ModelExtensions.Count(Files.Count, "file") }.Where(s => s.Length > 0));
        }
    }

    // MARK: Save to

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SaveToChoices))] private SaveTarget _saveTo;

    /// <summary>"Saving · 38 of 200" while a save that takes a moment runs, in place of Save to; else null.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsSaving), nameof(ShowsSaveTo))] private string? _saving;
    [ObservableProperty] private double _savingFraction;
    public bool IsSaving => Saving is not null;

    /// <summary>The shell's toast for a save that runs with the editor closed; null text when the save is over.</summary>
    public Action<string?, double>? SavingElsewhere { get; init; }

    /// <summary>Shows the editor again after its save failed, unless another dialog is open.</summary>
    public Action? Reopen { get; init; }

    /// <summary>The shell's toast for a save or a rename that fails with the editor closed or behind another dialog.</summary>
    public Action<string>? FailedElsewhere { get; init; }

    private void Failed(string what, Exception e, string unexpected = Guard.Unexpected)
    {
        Guard.Log(what, e);
        Error = Guard.DialogText(e, unexpected);
        FailedElsewhere?.Invoke(Error);
    }

    /// <summary>Asks the server how far the save is, twice a second, from <paramref name="after"/> its start until it ends.</summary>
    private async Task ShowProgress(int total, TimeSpan after, CancellationToken stop)
    {
        try
        {
            await Task.Delay(after, stop);
            var (done, all) = (0, total);
            while (!stop.IsCancellationRequested)
            {
                var text = $"Saving · {done} of {all}";
                var fraction = all == 0 ? 0 : (double)done / all;
                Saving = text;
                SavingFraction = fraction;
                SavingElsewhere?.Invoke(text, fraction);
                await Task.Delay(500, stop);
                if (await _api.SaveProgress(stop) is { } p)
                    (done, all) = (p.Done, p.Total);
            }
        }
        finally
        {
            Saving = null;
            SavingElsewhere?.Invoke(null, 1);
        }
    }

    public IReadOnlyList<Choice> SaveToChoices =>
    [
        new("Files", SaveTo == SaveTarget.Files, () => SaveTo = SaveTarget.Files),
        new("Only Coral", SaveTo == SaveTarget.Coral, () => SaveTo = SaveTarget.Coral),
    ];

    // MARK: Tags

    public ObservableCollection<IGridCell> Fields { get; } = [];
    public CompilationField Compilation { get; }
    public IReadOnlyList<TrackTagRow> Rows { get; private set; } = [];
    public static string TrackKeys => (OperatingSystem.IsMacOS() ? "⌘↑ and ⌘↓" : "Ctrl ↑ and Ctrl ↓") + " move between tracks";
    public ObservableCollection<IGridCell> Others { get; } = [];
    private readonly List<TagField> _others = [];
    private readonly List<NewTag> _added = [];
    public bool HasOthers => Others.Count > 0;

    /// <summary>The names of other apps' data. Nothing of it can be edited, and a save keeps it byte for byte.</summary>
    public string AppData { get; private set; } = "";
    public bool HasAppData => AppData.Length > 0;
    [ObservableProperty] private bool _appDataOpen;
    [RelayCommand] private void ToggleAppData() => AppDataOpen = !AppDataOpen;

    private void BuildTags()
    {
        TagField Shared(string key)
        {
            var values = Files.Select(f => f.Value(key)).Distinct().ToList();
            var was = values.Count == 1 ? values[0] : null;
            var data = IsDataValue(was) || (was is null && Files.Any(f => IsDataValue(f.Value(key))));
            var known = Known.FirstOrDefault(k => k.Key == key);
            return new TagField(key, TagName(key), known?.Span ?? OtherSpan, was, null, data, Changed)
            {
                Values = Files.Max(f => f.Counts.GetValueOrDefault(key, 1)),
            };
        }

        var single = Single;
        string[] order = single
            ? ["title", "artist", "album", "album_artist", "date", "genre", "label", "catalognumber", "track", "tracktotal", "disc", "disctotal", "initialkey", "bpm", "isrc", "upc"]
            : ["album", "album_artist", "date", "genre", "label", "catalognumber", "tracktotal", "disc", "disctotal", "upc"];
        foreach (var key in order) Fields.Add(Shared(key));
        Fields.Add(Compilation);
        Fields.Add(Shared("comment"));
        if (single)
        {
            var artist = (TagField)Fields[1];
            WatchCredits(artist, (TagField)Fields[0]);
        }
        else
        {
            Rows = Files.Select(f =>
            {
                TagField Own(string key) => new(key, TagName(key), 0, f.Value(key), f.Id, IsDataValue(f.Value(key)), Changed);
                var row = new TrackTagRow(f.Id, Own("track"), Own("title"), Own("artist"), Own("initialkey"), Own("bpm"), Own("isrc"), new FileLine());
                WatchCredits(row.Artist, row.Title);
                return row;
            }).ToList();
        }

        // Every other tag the files have: short ones first, then long text. Other apps' data is only named.
        var names = Files.SelectMany(f => f.Tags.Keys).Distinct().Where(k => Known.All(x => x.Key != k) && !IsAppData(k, Files)).ToList();
        var data = names.Where(k => Files.Any(f => IsDataValue(f.Value(k)))).ToList();
        AppData = string.Join(", ", data.Select(TagName).Concat(Files.SelectMany(f => f.AppData)).Distinct());
        var others = names.Except(data).OrderBy(k => Files.Any(f => IsLong(f.Value(k)))).ThenBy(k => k, StringComparer.Ordinal);
        foreach (var key in others)
        {
            var longest = Files.Max(f => f.Value(key).Length);
            var field = Shared(key);
            // The room a value needs, by what the files hold, so a field does not jump while you type.
            field = new TagField(key, field.Label, field.IsLong ? 0 : longest > 40 ? 3 : longest > 16 ? 2 : 1, field.Was, null, field.IsData, Changed) { Values = field.Values };
            _others.Add(field);
            Others.Add(field);
        }
    }

    /// <summary>Add tag: a name and a value under Other tags.</summary>
    [RelayCommand]
    private void AddTag()
    {
        var tag = new NewTag(Changed);
        _added.Add(tag);
        Others.Add(tag);
        OnPropertyChanged(nameof(HasOthers));
    }

    private IEnumerable<TagField> AllFields() =>
        Fields.OfType<TagField>().Concat(_others).Concat(Rows.SelectMany(r => new[] { r.Number, r.Title, r.Artist, r.Key, r.Bpm, r.Isrc }));

    /// <summary>What changes in each file: shared fields for every file, a row's fields for its own. "" removes a tag.</summary>
    internal IReadOnlyList<TrackTagsChangeDto> TagChanges()
    {
        var list = new List<TrackTagsChangeDto>();
        foreach (var f in Files)
        {
            var tags = new Dictionary<string, string>();
            foreach (var field in AllFields())
            {
                if (field.FileId is { } id && id != f.Id) continue;
                if ((field.Own is { } own ? own.GetValueOrDefault(f.Id) : field.Edited) is not { } v) continue;
                if (v != f.Value(field.Key)) tags[field.Key] = v.Trim().Length == 0 ? "" : v;
            }
            if (Compilation.Edited is { } c && c != f.Value("compilation")) tags["compilation"] = c;
            foreach (var n in _added)
            {
                var name = n.Name.Trim().ToLowerInvariant();
                if (name.Length > 0 && n.Value != f.Value(name)) tags[name] = n.Value;
            }
            if (tags.Count > 0) list.Add(new TrackTagsChangeDto { TrackId = f.Id, Tags = tags, Stamp = f.Stamp });
        }
        return list;
    }

    private void Changed()
    {
        Error = null;
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The guests and remixers Coral reads from a title and an artist, asked of the server, which knows the admin's never-split names.</summary>
    private void WatchCredits(TagField artist, TagField title)
    {
        CancellationTokenSource? wait = null;
        async Task Read()
        {
            wait?.Cancel();
            var mine = wait = new CancellationTokenSource();
            await Task.Delay(Wait, mine.Token);
            var credits = await _api.PreviewCredits(artist.Text, title.Text, mine.Token);
            if (mine.IsCancellationRequested) return;
            artist.Credits.Clear();
            foreach (var c in credits ?? []) if (c.Role != "Main") artist.Credits.Add(new CreditPill(c.Role, c.Name));
        }

        artist.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TagField.Text)) Read().Forget(); };
        title.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TagField.Text)) Read().Forget(); };
        Read().Forget();
    }

    // MARK: Fill from filename

    /// <summary>The Templates menu: Recent (the user's own), then Ready-made.</summary>
    public IReadOnlyList<MenuEntry> TemplatesMenu()
    {
        Action Pick(string template) => () =>
        {
            if (Renaming) RenameTemplate = template;
            else NamesTemplate = template;
        };
        List<MenuEntry> menu = [];
        var recent = Renaming ? RecentNames : RecentToRead.ToList();
        if (recent.Count > 0)
        {
            menu.Add(MenuEntry.Header("Recent"));
            menu.AddRange(recent.Select(p => new MenuEntry(p, null, Pick(p))));
            menu.Add(MenuEntry.Separator);
            menu.Add(MenuEntry.Header("Ready-made"));
        }
        menu.AddRange((Renaming ? [.. ReadyNames, AlbumFolder] : ReadyNames).Select(r => new MenuEntry(r.Label, null, Pick(r.Template)) { Detail = r.Template }));
        return menu;
    }

    /// <summary>Open: the filenames' values are in the tag fields, and change with every key typed here.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TagsPlace), nameof(TracksPlace))] private bool _filling;
    [ObservableProperty] private string _namesTemplate = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CaseChoices))] private TagCase _case = TagCase.Keep;
    /// <summary>One file: its name after find and replace.</summary>
    [ObservableProperty] private string _becomes = "";
    [ObservableProperty] private string? _misses;
    public ObservableCollection<SwapRow> Swaps { get; } = [];

    // Until the user types or picks a template, Coral picks the one that fits
    private bool _ownTemplate;
    private bool _picking;
    private string? _usedTemplate;
    private readonly List<TagField> _filledIn = [];

    /// <summary>While filling, the tracks come first, right under the template that fills them.</summary>
    public int TagsPlace => Filling ? 1 : 0;
    public int TracksPlace => Filling ? 0 : 1;

    public IReadOnlyList<Choice> CaseChoices => Cases.Select(c => new Choice(c.Label, Case == c.Case, () => Case = c.Case)).ToList();

    partial void OnCaseChanged(TagCase value) => Fill();

    partial void OnNamesTemplateChanged(string value)
    {
        if (_picking) return;
        _ownTemplate = true;
        Fill();
    }

    private void SwapsChanged()
    {
        foreach (var s in Swaps) s.IsLast = s == Swaps[^1];
        AddSwapCommand.NotifyCanExecuteChanged();
        Fill();
    }

    private bool CanAddSwap() => Swaps.Count > 0 && Swaps[^1].Find.Length > 0;

    [RelayCommand(CanExecute = nameof(CanAddSwap))]
    private void AddSwap()
    {
        Swaps.Add(new SwapRow(SwapsChanged));
        SwapsChanged();
    }

    [RelayCommand]
    private void RemoveSwap(SwapRow row)
    {
        Swaps.Remove(row);
        SwapsChanged();
    }

    /// <summary>Fill from filename: opens it, or closes it and keeps the values, as Done.</summary>
    [RelayCommand]
    private void ToggleFill()
    {
        if (Filling)
        {
            DoneFill();
            return;
        }
        Renaming = false;
        foreach (var field in AllFields()) field.StartFill();
        Swaps.Clear();
        Swaps.Add(new SwapRow(SwapsChanged) { IsLast = true });
        Case = TagCase.Keep;
        _ownTemplate = false;
        Filling = true;
        Fill();
    }

    [RelayCommand]
    private void DoneFill()
    {
        // Added for the template ({mix}): tags of the editor from here on
        _filledIn.Clear();
        CloseFill();
    }

    /// <summary>Takes back what the filenames filled. What the user typed stays.</summary>
    [RelayCommand]
    private void UndoFill()
    {
        foreach (var field in AllFields()) field.Fill(null);
        DropFilledIn([]);
        _usedTemplate = null;
        CloseFill();
    }

    private void CloseFill()
    {
        Filling = false;
        foreach (var row in Rows) row.File.Text = null;
        Changed();
    }

    private NameRead ReadName(TagFile f, string template, NameCleanup cleanup) =>
        new(f, TagTemplate.Read(template, new TemplateFile(f.Tags, f.FileName), cleanup));

    /// <summary>The template that fits the most of these filenames: the recent ones first, then the ready-made ones.</summary>
    private string BestTemplate(NameCleanup cleanup) =>
        RecentToRead.Concat(ReadyNames.Select(r => r.Template)).MaxBy(t => Files.Count(f => ReadName(f, t, cleanup).Result.Values is not null))!;

    /// <summary>Puts what the template reads from each cleaned-up filename into the tag fields.</summary>
    private void Fill()
    {
        if (!Filling) return;
        var cleanup = new NameCleanup(Swaps.Where(s => s.Find.Length > 0).Select(s => new TextSwap(s.Find, s.Replace)).ToList(), Case);
        if (!_ownTemplate)
        {
            _picking = true;
            NamesTemplate = BestTemplate(cleanup);
            _picking = false;
        }
        var read = Files.Select(f => ReadName(f, NamesTemplate, cleanup)).ToList();
        var keys = read[0].Result.Names.Select(KeyOf).ToList();
        AddFilledIn(keys);
        foreach (var field in AllFields())
        {
            var at = keys.IndexOf(field.Key);
            var values = at < 0 ? [] : read.Where(r => r.Result.Values?[at] is not null).ToDictionary(r => r.File.Id, r => r.Result.Values![at]!);
            if (field.FileId is { } id)
                field.Fill(values.TryGetValue(id, out var v) && !SameNumber(v, field.Was) ? v : null);
            else if (values.Count == Files.Count && values.Values.Distinct().Count() == 1)
                field.Fill(SameNumber(values.Values.First(), field.Was) ? null : values.Values.First());
            else
                field.Fill(null, values.Count > 0 ? values : null);
        }

        Becomes = TagTemplate.Swap(Files[0].Stem, cleanup.Swaps);
        foreach (var row in Rows)
        {
            var name = read.First(r => r.File.Id == row.FileId);
            row.File.Text = TagTemplate.Swap(name.File.Stem, cleanup.Swaps);
            row.File.Miss = name.Result.Values is null;
        }
        var misses = read.Count(r => r.Result.Values is null);
        Misses = misses == 0 ? null : Single ? "The template does not match this filename" : $"The template does not match {ModelExtensions.Count(misses, "file")}";
        _usedTemplate = misses < Files.Count ? NamesTemplate : null;
        Changed();
    }

    /// <summary>01 and 1 are the same number.</summary>
    private static bool SameNumber(string a, string? b) => int.TryParse(a, out var x) && int.TryParse(b, out var y) && x == y;

    /// <summary>A tag of the template that has no field yet ({mix}) gets one under Other tags, while the template has it.</summary>
    private void AddFilledIn(IReadOnlyList<string> keys)
    {
        DropFilledIn(keys);
        foreach (var key in keys.Where(k => k != "compilation" && AllFields().All(f => f.Key != k)).Distinct().ToList())
        {
            var field = new TagField(key, TagName(key), OtherSpan, "", null, false, Changed);
            field.StartFill();
            _filledIn.Add(field);
            _others.Add(field);
            Others.Add(field);
        }
        OnPropertyChanged(nameof(HasOthers));
    }

    private void DropFilledIn(IReadOnlyList<string> keep)
    {
        foreach (var field in _filledIn.Where(f => !keep.Contains(f.Key)).ToList())
        {
            _filledIn.Remove(field);
            _others.Remove(field);
            Others.Remove(field);
        }
        OnPropertyChanged(nameof(HasOthers));
    }

    // MARK: Confirm

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(RenameCommand))] private bool _busy;
    [ObservableProperty] private string? _error;

    /// <summary>Only when something would change.</summary>
    internal bool CanConfirm() => !Busy && !Renaming && TagChanges().Count > 0;

    /// <summary>Cancel: the shell's close, which asks first when there are changes. Without one, it closes.</summary>
    public Action? Dismiss { get; init; }

    [RelayCommand] private void Cancel() => (Dismiss ?? _close)();

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        Busy = true;
        Error = null;
        using var stop = new CancellationTokenSource();
        var changes = TagChanges();
        ShowProgress(changes.Count, TimeSpan.FromSeconds(1), stop.Token).Forget();
        // The save goes on without the editor; a toast says when it is done
        _close();
        try
        {
            if (SaveTo == SaveTarget.Files) changes = await WithFreshStamps(changes);
            var result = await _api.SaveTags(changes, SaveTo);
            if (_usedTemplate is { } template) Remember(template).Forget();
            _saved(result, only => _api.SaveTags(changes.Where(c => only.Contains(c.TrackId)).ToList(), SaveTarget.Coral, remember: false));
        }
        catch (Exception e)
        {
            Reopen?.Invoke();
            Failed("tag editor save", e);
        }
        finally
        {
            stop.Cancel();
            Busy = false;
        }
    }

    /// <summary>
    /// Coral writes a cover into a file while the editor is open, and the file then has a new stamp. A file whose tags
    /// are still those the editor shows gets it. One that another app changed keeps the old stamp: the server refuses it.
    /// </summary>
    private async Task<List<TrackTagsChangeDto>> WithFreshStamps(IReadOnlyList<TrackTagsChangeDto> changes)
    {
        var now = (await _api.ReadTags(changes.Select(c => c.TrackId).ToList())).Select(TagFile.From).ToDictionary(f => f.Id);
        var shown = Files.ToDictionary(f => f.Id);
        return changes.Select(c => now.TryGetValue(c.TrackId, out var file) && file.Tags.Count == shown[c.TrackId].Tags.Count && !file.Tags.Except(shown[c.TrackId].Tags).Any()
            ? c with { Stamp = file.Stamp } : c).ToList();
    }

    /// <summary>A template the user used goes first in their recent ones (ten at most).</summary>
    private async Task Remember(string template)
    {
        var s = await _api.TagEditorSettings();
        await _api.SaveTagEditorSettings(s with { RecentNameTemplates = new[] { template }.Concat(s.RecentNameTemplates.Where(t => t != template)).Take(10).ToList() });
    }
}

/// <summary>A file a save could not write: its name, why, and Save in Coral when that can still be done.</summary>
public sealed partial class NotSavedFile(FileResultDto result, Func<NotSavedFile, Task> saveInCoral) : ObservableObject
{
    public Guid TrackId { get; } = result.TrackId;
    public string FileName { get; } = result.FileName;
    /// <summary>Why the file was not saved, then why Save in Coral failed, if it did.</summary>
    [ObservableProperty] private string _reason = result.Reason ?? "";
    public bool CanSaveInCoral { get; } = result.CanSaveInCoral;
    [RelayCommand] private Task SaveInCoral() => saveInCoral(this);
}

/// <summary>
/// After a save or a rename, the files it could not change (read-only, a type Coral cannot write, a drive that is gone): each
/// with its reason and Save in Coral. A file that is playing or in use is never among them: it counts as saved.
/// </summary>
public sealed partial class NotSavedDialog : ObservableObject, IDialogOver
{
    public object? Back { get; init; }

    /// <param name="saveInCoral">Null after a rename: a file's name is nothing Coral can keep for itself.</param>
    /// <param name="did">What the files were to be: "saved", "renamed" or "converted".</param>
    public NotSavedDialog(IReadOnlyList<FileResultDto> failed, int saved, Func<IReadOnlyList<Guid>, Task>? saveInCoral, string? did = null)
    {
        did ??= saveInCoral is null ? "renamed" : "saved";
        Title = $"{ModelExtensions.Count(failed.Count, "file")} not {did}";
        Body = saved > 0 ? $"{ModelExtensions.Count(saved, "file")} {did}." : null;
        foreach (var f in failed)
        {
            Files.Add(new NotSavedFile(f, async file =>
            {
                if (saveInCoral is null) return;
                try
                {
                    await saveInCoral([file.TrackId]);
                    Files.Remove(file);
                }
                catch (Exception e)
                {
                    Guard.Log($"save in Coral {file.TrackId}", e);
                    file.Reason = Guard.DialogText(e);
                }
            }));
        }
    }

    public string Title { get; }
    public string? Body { get; }
    public bool HasBody => Body is not null;
    public ObservableCollection<NotSavedFile> Files { get; } = [];
}

public sealed partial class ShellViewModel
{
    /// <summary>Edit tags (admins, online): the tag editor for a track, an album or a playlist.</summary>
    private MenuEntry? EditTagsEntry(Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks, string? name, Uri? cover) =>
        IsAdmin && !Offline ? new("Edit tags", Icons.Rename, () => OpenTagEditor(tracks, name, cover).Forget()) : null;

    /// <summary>Reads the tracks' tags and the user's settings, then opens the editor.</summary>
    public Task OpenTagEditor(Func<Task<IReadOnlyList<SimpleTrackDto>>> load, string? name, Uri? cover) => Guarded(async () =>
    {
        if (Api is not { } api) return;
        var tracks = await load();
        if (tracks.Count == 0) return;
        var files = api.ReadTags(tracks.Select(t => t.Id).ToList());
        var settings = api.TagEditorSettings();
        await Task.WhenAll(files, settings);
        var art = cover ?? AlbumArt(tracks[0].Album.Id, "Original");
        var title = name ?? (tracks.Count == 1 ? tracks[0].Title : $"{tracks.Count} tracks");
        Guid? album = tracks.All(t => t.Album.Id == tracks[0].Album.Id) ? tracks[0].Album.Id : null;
        TagEditorDialog? dialog = null;
        dialog = new TagEditorDialog(api, title, art, files.Result, settings.Result,
            // A save that ends after the editor closed must not close another one opened meanwhile
            () =>
            {
                if (Modal == dialog) Modal = null;
                // Its cover is open over it: that stays, and has nothing to go back to
                else if (Modal is CoverDialog cover && cover.Back == dialog) cover.Back = null;
            }, (result, inCoral) => TagsSaved(result, inCoral, art))
        {
            Dismiss = CloseModal,
            AlbumId = album,
            ShowCover = () => OpenCover(dialog!, album!.Value),
            Renamed = result => TagsSaved(result, null, art),
            Reopen = () => Modal ??= dialog,
            SavingElsewhere = (text, fraction) => SavingToast(dialog, text, fraction, art),
            FailedElsewhere = text =>
            {
                if (Modal != dialog) ShowToast(new ToastViewModel(art, text, null));
            },
        };
        Modal = dialog;
    });

    /// <summary>A save that runs with its editor closed: "Saving · 38 of 200" with a bar, until the saved toast.</summary>
    private void SavingToast(TagEditorDialog? dialog, string? text, double fraction, Uri? cover)
    {
        if (text is null)
        {
            if (Toast is { HasProgress: true }) Toast = null;
            return;
        }
        if (Modal != dialog) ShowToast(new ToastViewModel(cover, text, null) { Sticky = true, Progress = fraction });
    }

    /// <summary>
    /// After a save: the toast with Undo, the open page again, and the files that could not be saved in their dialog,
    /// each with Save in Coral. Files that wait count as saved: Coral writes them when they are free.
    /// </summary>
    /// <param name="inCoral">Save in Coral; null after a rename.</param>
    /// <param name="coverOf">The album, when its cover was saved.</param>
    internal void TagsSaved(TagsSaveResultDto result, Func<IReadOnlyList<Guid>, Task<TagsSaveResultDto>>? inCoral, Uri? cover, Guid? coverOf = null)
    {
        var text = coverOf is not null ? "Saved the cover." : $"{(inCoral is null ? "Renamed" : "Saved")} {ModelExtensions.Count(result.Saved, "file")}.";
        SavedToast(result, text, cover, coverOf);
        var failed = result.Results.Where(r => r.Outcome == FileOutcome.NotSaved && r.Reason is { Length: > 0 }).ToList();
        if (failed.Count == 0) return;
        var open = Modal as CoverDialog;
        Func<IReadOnlyList<Guid>, Task>? saveInCoral = inCoral is null ? null : async only =>
        {
            var saved = await inCoral(only);
            SavedToast(saved, coverOf is null ? $"Saved {ModelExtensions.Count(saved.Saved, "file")}." : text, cover, coverOf);
        };
        var dialog = new NotSavedDialog(failed, result.Saved, saveInCoral) { Back = open is null ? Modal : open.Back };
        // An open cover, and a picture picked there, stays: the files wait behind it
        if (open is null) Modal = dialog;
        else open.Back = dialog;
    }

    /// <summary>The page of an album the save emptied goes to the album its tracks are on now.</summary>
    private void FollowAlbums(TagsSaveResultDto result)
    {
        if (CurrentPage is AlbumPageViewModel page && result.AlbumMoves.FirstOrDefault(m => m.From == page.Id) is { } move)
            OpenAlbum(move.To);
    }

    private void SavedToast(TagsSaveResultDto result, string text, Uri? cover, Guid? coverOf)
    {
        FollowAlbums(result);
        if (coverOf is { } album && result.Saved > 0)
        {
            ShowNewCover(album);
            cover = AlbumArt(album);
        }
        LibraryChanged();
        if (result.Saved == 0) return;
        ShowToast(new ToastViewModel(cover, text, result.CanUndo ? () => UndoTagSave(cover, coverOf) : null));
    }

    private Task UndoTagSave(Uri? cover, Guid? coverOf) => Guarded(async () =>
    {
        var result = await Api!.UndoTags();
        if (coverOf is { } album) ShowNewCover(album);
        FollowAlbums(result);
        LibraryChanged();
        // The files of an open editor may have their old names again
        for (var open = Modal; open is not null; open = (open as IDialogOver)?.Back)
            if (open is TagEditorDialog editor) editor.NamesChanged().Forget();
        // A file that couldn't be put back says why (in use, no access, changed since); Undo can be tried again
        if (result.Results.FirstOrDefault(r => r.Outcome == FileOutcome.NotSaved) is { } failed)
            ShowToast(new ToastViewModel(cover, failed.Reason ?? "This file changed since.", null));
    });
}
