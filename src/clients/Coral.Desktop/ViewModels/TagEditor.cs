using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A cell of a <c>SpanGrid</c>: how many of its columns it takes, 0 for the whole width.</summary>
public interface IGridCell
{
    int Span { get; }
}

public enum TagTab { Tags, Rename, Names, Cover }

/// <summary>What a save was, for its toast.</summary>
public enum TagSaveKind { Tags, Rename, Cover }

/// <summary>One file as the editor works on it: its tags by Coral's key (only those with a value), and what the server said about it.</summary>
public sealed record TagFile(Guid Id, string FileName, string Stamp, IReadOnlyDictionary<string, string> Tags, IReadOnlyList<string> AppData)
{
    public string Value(string key) => Tags.GetValueOrDefault(key) ?? "";

    /// <summary>How many values the file stores for a tag (several frames, or two names): their values are joined.</summary>
    public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();
    public string Stem => Path.GetFileNameWithoutExtension(FileName);

    public static TagFile From(TrackTagsDto t) => new(t.TrackId, t.FileName, t.Stamp,
        t.Tags.Where(x => x.Value is not null).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Last().Value!),
        t.AppData.Select(a => a.Name).ToList())
    {
        Counts = t.Tags.Where(x => x.Count > 1).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Max(x => x.Count)),
    };
}

/// <summary>A segment of a segmented control: the tabs, Save to, Case.</summary>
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
public sealed record CaseOption(NameCase Case, string Label);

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

    public string Text
    {
        get => Edited ?? Was ?? "";
        set
        {
            if (IsData || value == Text) return;
            Edited = value;
            _changed();
        }
    }

    /// <summary>Changed, not saved yet: a light edge and a light name.</summary>
    public bool Changed => Edited is not null && Edited != Was;

    public string Watermark => Was is null ? "Different values" : "";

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

    /// <summary>Back to the files' value, after the tags were saved.</summary>
    public void Reset()
    {
        Edited = null;
        OnPropertyChanged(nameof(On));
        OnPropertyChanged(nameof(Mixed));
    }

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

/// <summary>Other apps' data, one read-only line each: a save keeps it byte for byte.</summary>
public sealed record AppDataLine(string Name) : IGridCell
{
    public int Span => 0;
    public string Text => TagEditorDialog.DataLine;
}

/// <summary>A row of the track table (several files): #, Title, Artist, Key, BPM, ISRC.</summary>
public sealed record TrackTagRow(TagField Number, TagField Title, TagField Artist, TagField Key, TagField Bpm, TagField Isrc);

/// <summary>Tag to filename: a folder line, or a file's new name with what it was.</summary>
public sealed record RenameLine(bool IsFolder, string Text, string From, bool Same, bool Needs, bool Rule);

/// <summary>Filename to tag: a cell of the table; a header, a value, or a file that does not match.</summary>
public sealed record NameCell(string Text, int Span, bool Header = false, bool Miss = false) : IGridCell;

public sealed record NameRow(IReadOnlyList<NameCell> Cells, int Columns);

/// <summary>Find and Replace with: one row each.</summary>
public sealed partial class SwapRow(Action changed) : ObservableObject
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ReplaceWatermark))] private string _find = "";
    [ObservableProperty] private string _replace = "";
    [ObservableProperty] private bool _isLast;
    public string ReplaceWatermark => Find.Length > 0 ? "Nothing" : "";
    partial void OnFindChanged(string value) => changed();
    partial void OnReplaceChanged(string value) => changed();
}

/// <summary>
/// The tag editor (admins): one dialog with four tabs, Tags, Tag to filename, Filename to tag and Cover, as Coral.Web's.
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

    internal static string TagName(string key) => Known.FirstOrDefault(k => k.Key == key)?.Label ?? key.ToUpperInvariant();

    /// <summary>Names people use for the fields a file stores under another key.</summary>
    private static readonly Dictionary<string, string> Aliases = new() { ["albumartist"] = "album_artist", ["year"] = "date", ["tracknumber"] = "track", ["discnumber"] = "disc", ["key"] = "initialkey" };

    /// <summary>The field's key for a tag as people write it: ALBUMARTIST is album_artist.</summary>
    internal static string KeyOf(string name) => Aliases.GetValueOrDefault(name.ToLowerInvariant()) ?? name.ToLowerInvariant();

    /// <summary>Tags other apps keep for themselves: DJ software's markers, or values that are not text.</summary>
    private static readonly string[] AppDataPrefixes = ["serato_", "traktor", "rekordbox", "engine_"];

    private static bool IsAppData(string key, IReadOnlyList<TagFile> files) =>
        AppDataPrefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || files.Any(f => f.Value(key).Any(c => c is < '\u0009' or (> '\u000d' and < '\u0020')));

    /// <summary>Data another app keeps in a tag (Serato's cue points): "application/…" as base64.</summary>
    private static bool IsDataValue(string? v) => v is not null && v.Trim().StartsWith("YXBwbGljYXRpb24v", StringComparison.Ordinal);

    internal static bool IsLong(string? v) => v is not null && (v.Length > 80 || v.Contains('\n'));

    /// <summary>Tags that hold a number or a key: their column is narrow, the names get the room.</summary>
    private static readonly HashSet<string> ShortTags = ["track", "tracktotal", "disc", "disctotal", "date", "bpm", "initialkey"];

    /// <summary>Ready-made templates, and the user's own recent ones first.</summary>
    internal static readonly IReadOnlyList<ReadyTemplate> ReadyRename =
    [
        new("Number, artist, title", "{track} - {artist} - {title}"),
        new("Artist and title", "{artist} - {title}"),
        new("Number and title", "{track} - {title}"),
        new("Album folder, numbered", "{albumartist} - {album} ({year})/{track} - {title}"),
    ];

    internal static readonly IReadOnlyList<ReadyTemplate> ReadyNames = ReadyRename.Take(3).ToList();

    private static readonly CaseOption[] Cases =
        [new(NameCase.Keep, "As is"), new(NameCase.Title, "Title Case"), new(NameCase.Sentence, "Sentence case"), new(NameCase.Lower, "lower"), new(NameCase.Upper, "UPPER")];

    private readonly ICoralApi _api;
    private readonly Action _close;
    private readonly Func<Task<string?>>? _pickPicture;
    private readonly Action<TagsSaveResultDto, TagSaveKind, Func<IReadOnlyList<Guid>, Task<TagsSaveResultDto>>?> _saved;

    public TagEditorDialog(ICoralApi api, string title, Uri? cover, IReadOnlyList<TrackTagsDto> tracks, TagEditorSettingsDto settings, bool folderOffered,
        Action close, Func<Task<string?>>? pickPicture, Action<TagsSaveResultDto, TagSaveKind, Func<IReadOnlyList<Guid>, Task<TagsSaveResultDto>>?> saved)
    {
        _api = api;
        _close = close;
        _pickPicture = pickPicture;
        _saved = saved;
        Title = title;
        Cover = cover;
        Files = tracks.Select(TagFile.From).ToList();
        FolderOffered = folderOffered;
        RecentRename = settings.RecentRenameTemplates;
        RecentNames = settings.RecentNameTemplates;
        _saveTo = settings.SaveTo == SaveTarget.Coral ? SaveTarget.Coral : SaveTarget.Files;
        Compilation = new CompilationField(Files, Changed);
        BuildTags();
        Swaps.Add(new SwapRow(SwapsChanged) { IsLast = true });
        _renameTemplate = BestRename();
        _namesTemplate = BestNames();
        _firstTemplates = new Templates(_renameTemplate, _namesTemplate);
    }

    private sealed record Templates(string Rename, string Names);
    private readonly Templates _firstTemplates;

    /// <summary>What the user typed or picked: closing the editor then asks first.</summary>
    public bool HasChanges =>
        TagChanges().Count > 0 || _added.Any(n => n.Name.Trim().Length > 0 || n.Value.Length > 0) || CoverChanged
        || RenameTemplate != _firstTemplates.Rename || NamesTemplate != _firstTemplates.Names
        || Case != NameCase.Keep || Swaps.Any(s => s.Find.Length > 0 || s.Replace.Length > 0);

    public string Title { get; }
    public Uri? Cover { get; }
    public IReadOnlyList<TagFile> Files { get; private set; }
    private IReadOnlyList<Guid> Ids => Files.Select(f => f.Id).ToList();
    public bool Single => Files.Count == 1;
    public bool Many => !Single;
    public bool FolderOffered { get; }
    public IReadOnlyList<string> RecentRename { get; }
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

    // MARK: Tabs

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tabs), nameof(IsTags), nameof(IsRename), nameof(IsNames), nameof(IsCover), nameof(ConfirmLabel), nameof(SaveToChoices), nameof(ShowSaveTo))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private TagTab _tab = TagTab.Tags;

    public bool IsTags => Tab == TagTab.Tags;
    public bool IsRename => Tab == TagTab.Rename;
    public bool IsNames => Tab == TagTab.Names;
    public bool IsCover => Tab == TagTab.Cover;

    public IReadOnlyList<Choice> Tabs =>
    [
        new("Tags", Tab == TagTab.Tags, () => Tab = TagTab.Tags),
        new("Tag to filename", Tab == TagTab.Rename, () => Tab = TagTab.Rename),
        new("Filename to tag", Tab == TagTab.Names, () => Tab = TagTab.Names),
        new("Cover", Tab == TagTab.Cover, () => Tab = TagTab.Cover),
    ];

    partial void OnTabChanged(TagTab value)
    {
        Error = null;
        if (value == TagTab.Rename && _renameFor != RenameTemplate) _ = PreviewRename(wait: false);
        if (value == TagTab.Names && _namesFor != NamesKey()) _ = PreviewNames(wait: false);
    }

    [RelayCommand] private void ShowCover() => Tab = TagTab.Cover;

    // MARK: Save to

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SaveToChoices))] private SaveTarget _saveTo;

    /// <summary>Folder is for a cover only, when the folder holds this one album: on the other tabs it means the files.</summary>
    public SaveTarget To => SaveTo == SaveTarget.Folder && (Tab != TagTab.Cover || !FolderOffered) ? SaveTarget.Files : SaveTo;

    public bool ShowSaveTo => Tab != TagTab.Rename && Saving is null;

    /// <summary>"Saving · 38 of 200" while a save that takes a moment runs, in place of Save to; else null.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowSaveTo), nameof(IsSaving))] private string? _saving;
    [ObservableProperty] private double _savingFraction;
    public bool IsSaving => Saving is not null;

    /// <summary>The shell's toast for a save that runs with the editor closed; null text when the save is over.</summary>
    public Action<string?, double>? SavingElsewhere { get; init; }

    public static string SavingText(SaveKind kind, int done, int total) => $"{(kind == SaveKind.Rename ? "Renaming" : "Saving")} · {done} of {total}";

    /// <summary>Asks the server how far the save is, twice a second, from a moment after it starts until it ends.</summary>
    private async Task ShowProgress(SaveKind kind, int total, CancellationToken stop)
    {
        try
        {
            await Task.Delay(300, stop);
            var (done, all) = (0, total);
            while (!stop.IsCancellationRequested)
            {
                var text = SavingText(kind, done, all);
                var fraction = all == 0 ? 0 : (double)done / all;
                Saving = text;
                SavingFraction = fraction;
                SavingElsewhere?.Invoke(text, fraction);
                await Task.Delay(500, stop);
                if (await _api.SaveProgress(stop) is { } p)
                    (kind, done, all) = (p.Kind, p.Done, p.Total);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or CoralApiException)
        {
        }
        finally
        {
            Saving = null;
            SavingElsewhere?.Invoke(null, 1);
        }
    }

    public IReadOnlyList<Choice> SaveToChoices
    {
        get
        {
            List<Choice> list = [new("Files", To == SaveTarget.Files, () => SaveTo = SaveTarget.Files)];
            if (Tab == TagTab.Cover && FolderOffered) list.Add(new("Folder", To == SaveTarget.Folder, () => SaveTo = SaveTarget.Folder));
            list.Add(new("Only Coral", To == SaveTarget.Coral, () => SaveTo = SaveTarget.Coral));
            return list;
        }
    }

    // MARK: Tags

    public ObservableCollection<IGridCell> Fields { get; } = [];
    public CompilationField Compilation { get; }
    public IReadOnlyList<TrackTagRow> Rows { get; private set; } = [];
    public ObservableCollection<IGridCell> Others { get; } = [];
    private readonly List<TagField> _others = [];
    private readonly List<NewTag> _added = [];
    public bool HasOthers => Others.Count > 0;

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
                var row = new TrackTagRow(Own("track"), Own("title"), Own("artist"), Own("initialkey"), Own("bpm"), Own("isrc"));
                WatchCredits(row.Artist, row.Title);
                return row;
            }).ToList();
        }

        // Every other tag the files have, long text too; short ones first, then long text, then other apps' data.
        var others = Files.SelectMany(f => f.Tags.Keys).Distinct().Where(k => Known.All(x => x.Key != k) && !IsAppData(k, Files))
            .OrderBy(k => Files.Any(f => IsDataValue(f.Value(k))) ? 2 : Files.Any(f => IsLong(f.Value(k))) ? 1 : 0)
            .ThenBy(k => k, StringComparer.Ordinal);
        foreach (var key in others)
        {
            var longest = Files.Max(f => f.Value(key).Length);
            var field = Shared(key);
            // The room a value needs, by what the files hold, so a field does not jump while you type.
            field = new TagField(key, field.Label, field.IsData || field.IsLong ? 0 : longest > 40 ? 3 : longest > 16 ? 2 : 1, field.Was, null, field.IsData, Changed) { Values = field.Values };
            _others.Add(field);
            Others.Add(field);
        }
        foreach (var name in Files.SelectMany(f => f.AppData).Distinct()) Others.Add(new AppDataLine(name));
    }

    /// <summary>Add tag: a name and a value under Other tags.</summary>
    [RelayCommand]
    private void AddTag()
    {
        var tag = new NewTag(Changed);
        _added.Add(tag);
        // New tags go after the other tags, before other apps' data.
        var at = Others.TakeWhile(o => o is not AppDataLine).Count();
        Others.Insert(at, tag);
        OnPropertyChanged(nameof(HasOthers));
    }

    private IEnumerable<TagField> AllFields() =>
        Fields.OfType<TagField>().Concat(_others).Concat(Rows.SelectMany(r => new[] { r.Number, r.Title, r.Artist, r.Key, r.Bpm, r.Isrc }));

    /// <summary>What the Tags tab changes in each file: shared fields for every file, a row's fields for its own. "" removes a tag.</summary>
    internal IReadOnlyList<TrackTagsChangeDto> TagChanges()
    {
        var list = new List<TrackTagsChangeDto>();
        foreach (var f in Files)
        {
            var tags = new Dictionary<string, string>();
            foreach (var field in AllFields())
            {
                if (field.Edited is not { } v || (field.FileId is { } id && id != f.Id)) continue;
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
            try
            {
                await Task.Delay(Wait, mine.Token);
                var credits = await _api.PreviewCredits(artist.Text, title.Text, mine.Token);
                if (mine.IsCancellationRequested) return;
                artist.Credits.Clear();
                foreach (var c in credits ?? []) if (c.Role != "Main") artist.Credits.Add(new CreditPill(c.Role, c.Name));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"[Coral] credits: {e.Message}");
            }
        }

        artist.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TagField.Text)) _ = Read(); };
        title.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TagField.Text)) _ = Read(); };
        _ = Read();
    }

    // MARK: Templates

    /// <summary>The tags a template needs outside brackets: what stands in (…) or […] may be missing.</summary>
    private static IEnumerable<string> Needed(string template)
    {
        var plain = Regex.Replace(template, @"[\[(][^\[\]()]*\{[^{}]*\}[^\[\]()]*[\])]", "");
        return Regex.Matches(plain, @"\{([^{}:]+)(?::[^{}]*)?\}").Select(m => m.Groups[1].Value.Trim().ToLowerInvariant());
    }

    private static bool Has(TagFile f, string name) => name switch
    {
        "format" or "filename" => true,
        "year" => Regex.IsMatch(f.Value("date"), @"\d{4}"),
        _ => f.Value(KeyOf(name)).Length > 0,
    };

    /// <summary>The first template that every one of these files has the tags for.</summary>
    private string BestRename() =>
        RecentRename.Concat(ReadyRename.Select(r => r.Template)).FirstOrDefault(p => Files.All(f => Needed(p).All(n => Has(f, n)))) ?? "{title}";

    /// <summary>Whether a file name fits a template: the template's {tags} are the parts between its text.</summary>
    private static bool Fits(string template, TagFile f)
    {
        var rx = string.Concat(Regex.Split(template, @"(\{[^{}]+\})").Select(part => Regex.IsMatch(part, @"^\{[^{}]+\}$") ? "(.+?)" : Regex.Escape(part)));
        return Regex.IsMatch(f.Stem, $"^{rx}$");
    }

    /// <summary>The template that fits the most of these file names: the recent ones first, then the ready-made ones.</summary>
    private string BestNames()
    {
        var all = RecentNames.Concat(ReadyNames.Select(r => r.Template)).ToList();
        int Count(string p) => Files.Count(f => Fits(p, f));
        return all.Aggregate(all[0], (best, p) => Count(p) > Count(best) ? p : best);
    }

    /// <summary>The Templates menu: Recent (the user's own), then Ready-made.</summary>
    public IReadOnlyList<MenuEntry> TemplatesMenu()
    {
        var names = Tab == TagTab.Names;
        var recent = names ? RecentNames : RecentRename;
        var ready = names ? ReadyNames : ReadyRename;
        Action<string> pick = names ? p => NamesTemplate = p : p => RenameTemplate = p;
        List<MenuEntry> menu = [];
        if (recent.Count > 0)
        {
            menu.Add(MenuEntry.Header("Recent"));
            menu.AddRange(recent.Select(p => new MenuEntry(p, null, () => pick(p))));
            menu.Add(MenuEntry.Separator);
            menu.Add(MenuEntry.Header("Ready-made"));
        }
        menu.AddRange(ready.Select(r => new MenuEntry(r.Label, null, () => pick(r.Template)) { Detail = r.Template }));
        return menu;
    }

    // MARK: Tag to filename

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private string _renameTemplate;
    private string? _renameFor;
    private CancellationTokenSource? _renameWait;
    private RenamePreviewDto? _rename;

    [ObservableProperty] private IReadOnlyList<RenameLine> _renameLines = [];
    [ObservableProperty] private string? _renameProblem;
    [ObservableProperty] private IReadOnlyList<string> _renameNotes = [];

    partial void OnRenameTemplateChanged(string value) => _ = PreviewRename(wait: true);

    /// <summary>Each file's new name from the server, a moment after the last key.</summary>
    private async Task PreviewRename(bool wait)
    {
        _renameWait?.Cancel();
        var mine = _renameWait = new CancellationTokenSource();
        var template = RenameTemplate;
        try
        {
            if (wait) await Task.Delay(Wait, mine.Token);
            var preview = await _api.PreviewRename(Ids, template, mine.Token);
            if (mine.IsCancellationRequested) return;
            _rename = preview;
            _renameFor = template;
            ShowRename(preview);
        }
        catch (OperationCanceledException)
        {
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] rename preview: {e.Message}");
        }
        ConfirmCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ConfirmLabel));
    }

    /// <summary>"Album artist, album &amp; track are empty"</summary>
    private static string NeedsLine(IReadOnlyList<string> names)
    {
        var parts = names.Select(n => TagName(KeyOf(n)).ToLowerInvariant()).ToList();
        var text = parts.Count < 2 ? string.Concat(parts) : $"{string.Join(", ", parts.Take(parts.Count - 1))} & {parts[^1]}";
        return text.Length == 0 ? "" : $"{char.ToUpperInvariant(text[0])}{text[1..]} {(names.Count == 1 ? "is" : "are")} empty";
    }

    private void ShowRename(RenamePreviewDto p)
    {
        // No file has what the template needs: one error under the template. Only some: a note on their rows.
        var stuck = p.Error is null && p.Files.All(x => x.Blocked);
        RenameProblem = p.Error ?? (stuck ? $"{NeedsLine(p.Files.SelectMany(x => x.Needs).Distinct().ToList())}. Fill in the tag first, or change the template." : null);
        var lines = new List<RenameLine>();
        if (p.Error is null)
        {
            string? folder = null;
            foreach (var x in p.Files)
            {
                var own = x.Blocked ? "" : x.Folder;
                var afterFolder = false;
                if (own.Length > 0 && own != folder)
                {
                    lines.Add(new RenameLine(true, own, "", false, false, lines.Count > 0));
                    afterFolder = true;
                }
                folder = own;
                var same = x.Blocked || x.Name == x.Now;
                var from = x.Blocked ? stuck ? "Keeps its name" : NeedsLine(x.Needs) : x.Name == x.Now ? "Same name" : $"Now {x.Now}";
                lines.Add(new RenameLine(false, x.Blocked ? x.Now : x.Name, from, same, x.Blocked && !stuck, lines.Count > 0 && !afterFolder));
            }
        }
        RenameLines = lines;
        var notes = new List<string>();
        if (p.Error is null && p.Files.Any(x => x.Moves))
            notes.Add(Files.Count == 1 ? "The file moves to this folder." : "The files move to this folder, with the cover image.");
        if (p.Error is null && p.Files.Any(x => x.Changes)) notes.Add("Other apps, such as Rekordbox, lose renamed files.");
        if (p.Error is null && p.CueFiles && p.Files.Any(x => x.Changes)) notes.Add("Coral does not change .cue files.");
        RenameNotes = notes;
    }

    private int RenameCount => _rename is { Error: null } r && _renameFor == RenameTemplate ? r.Count : 0;

    // MARK: Filename to tag

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private string _namesTemplate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CaseChoices))] private NameCase _case = NameCase.Keep;
    public ObservableCollection<SwapRow> Swaps { get; } = [];
    private string? _namesFor;
    private CancellationTokenSource? _namesWait;
    private FromNamesPreviewDto? _names;

    [ObservableProperty] private IReadOnlyList<NameRow> _nameRows = [];
    [ObservableProperty] private string? _misses;

    public IReadOnlyList<Choice> CaseChoices => Cases.Select(c => new Choice(c.Label, Case == c.Case, () => Case = c.Case)).ToList();

    partial void OnNamesTemplateChanged(string value) => _ = PreviewNames(wait: true);
    partial void OnCaseChanged(NameCase value) => _ = PreviewNames(wait: false);

    private void SwapsChanged()
    {
        foreach (var s in Swaps) s.IsLast = s == Swaps[^1];
        AddSwapCommand.NotifyCanExecuteChanged();
        _ = PreviewNames(wait: true);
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

    private string NamesKey() => $"{NamesTemplate}\u0000{Case}\u0000{string.Join("\u0000", Swaps.Select(s => $"{s.Find}\u0001{s.Replace}"))}";

    private async Task PreviewNames(bool wait)
    {
        _namesWait?.Cancel();
        var mine = _namesWait = new CancellationTokenSource();
        var key = NamesKey();
        var request = new FromNamesRequestDto
        {
            TrackIds = Ids, Template = NamesTemplate, Case = Case,
            Replace = Swaps.Where(s => s.Find.Length > 0).Select(s => new TextSwapDto { Find = s.Find, Replace = s.Replace }).ToList(),
        };
        try
        {
            if (wait) await Task.Delay(Wait, mine.Token);
            var preview = await _api.PreviewFromNames(request, mine.Token);
            if (mine.IsCancellationRequested) return;
            _names = preview;
            _namesFor = key;
            ShowNames(preview);
        }
        catch (OperationCanceledException)
        {
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] names preview: {e.Message}");
        }
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private void ShowNames(FromNamesPreviewDto p)
    {
        var spans = p.Names.Select(n => ShortTags.Contains(KeyOf(n)) ? 1 : 3).ToList();
        var columns = Math.Max(1, spans.Sum());
        var rows = new List<NameRow> { new(p.Names.Select((n, i) => new NameCell(TagName(KeyOf(n)), spans[i], Header: true)).ToList(), columns) };
        rows.AddRange(p.Files.Select(f => f.Values is { } values
            ? new NameRow(values.Select((v, i) => new NameCell(v, i < spans.Count ? spans[i] : 1)).ToList(), columns)
            : new NameRow([new NameCell(f.FileName, 0, Miss: true)], columns)));
        NameRows = rows;
        Misses = p.Misses switch
        {
            0 => null,
            1 => "Template cannot be applied to 1 file, it does not match",
            var n => $"Template cannot be applied to {n} files, they do not match",
        };
    }

    /// <summary>What Filename to tag changes in each file, as the server read it.</summary>
    internal IReadOnlyList<TrackTagsChangeDto> NameChanges() =>
        _names is { } p && _namesFor == NamesKey()
            ? p.Files.Where(f => f.Changes.Count > 0)
                .Select(f => new TrackTagsChangeDto { TrackId = f.TrackId, Tags = f.Changes, Stamp = Files.FirstOrDefault(x => x.Id == f.TrackId)?.Stamp }).ToList()
            : [];

    // MARK: Cover

    /// <summary>A cover picked and not saved yet; <see cref="CoverRemoved"/>: the cover is to be removed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoverChanged), nameof(HasNewCover), nameof(ShowsCover), nameof(HasCover), nameof(CoverHint), nameof(CoverLine))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private Bitmap? _newCover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoverChanged), nameof(ShowsCover), nameof(HasCover), nameof(CoverHint), nameof(CoverLine))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _coverRemoved;

    private byte[]? _picture;
    private string _pictureName = "cover";

    public bool CoverChanged => NewCover is not null || CoverRemoved;
    public bool HasNewCover => NewCover is not null;
    /// <summary>The cover as it is now, unless a new one or none replaces it.</summary>
    public bool ShowsCover => !CoverChanged;
    public Uri? ShownCover => CoverRemoved ? null : Cover;
    public bool HasCover => NewCover is not null || (!CoverRemoved && Cover is not null);
    public string CoverHint => HasCover ? "Replace" : "Add cover";

    /// <summary>"1200 × 1200 · 340 KB", or that the cover goes.</summary>
    public string CoverLine => NewCover is { } b
        ? $"{b.PixelSize.Width} × {b.PixelSize.Height} · {Size(_picture?.Length ?? 0)}"
        : CoverRemoved ? "The cover will be removed." : "";

    private static string Size(long bytes) => bytes >= 1_000_000
        ? $"{(bytes / 1e6).ToString("0.0", CultureInfo.InvariantCulture)} MB"
        : $"{Math.Max(1, Math.Round(bytes / 1e3))} KB";

    [RelayCommand]
    private async Task PickCover()
    {
        if (_pickPicture is null || await _pickPicture() is not { } path) return;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            TakePicture(bytes, Path.GetFileName(path));
        }
        catch (IOException e)
        {
            Console.Error.WriteLine($"[Coral] cover {path}: {e.Message}");
            Error = "This file is not a picture.";
        }
    }

    /// <summary>A picked file: anything that is not a picture says so and changes nothing.</summary>
    internal void TakePicture(byte[] bytes, string name)
    {
        Bitmap picture;
        try
        {
            using var stream = new MemoryStream(bytes);
            picture = new Bitmap(stream);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] cover {name}: {e.Message}");
            Error = "This file is not a picture.";
            return;
        }
        Error = null;
        _picture = bytes;
        _pictureName = name;
        CoverRemoved = false;
        NewCover = picture;
        Tab = TagTab.Cover;
    }

    [RelayCommand]
    private void RemoveCover()
    {
        NewCover = null;
        _picture = null;
        CoverRemoved = true;
        OnPropertyChanged(nameof(ShownCover));
    }

    [RelayCommand]
    private void UndoCover()
    {
        NewCover = null;
        _picture = null;
        CoverRemoved = false;
        OnPropertyChanged(nameof(ShownCover));
    }

    // MARK: Confirm

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private bool _busy;
    [ObservableProperty] private string? _error;

    public string ConfirmLabel => Tab switch
    {
        TagTab.Rename => RenameCount > 0 ? $"Rename {ModelExtensions.Count(RenameCount, "file")}" : "Rename",
        TagTab.Cover => "Save cover",
        _ => "Save",
    };

    /// <summary>Only when something would change.</summary>
    internal bool CanConfirm() => !Busy && Tab switch
    {
        TagTab.Tags => TagChanges().Count > 0,
        TagTab.Rename => RenameCount > 0,
        TagTab.Names => NameChanges().Count > 0,
        _ => CoverChanged,
    };

    /// <summary>Cancel: the shell's close, which asks first when there are changes. Without one, it closes.</summary>
    public Action? Dismiss { get; init; }

    [RelayCommand] private void Cancel() => (Dismiss ?? _close)();

    /// <summary>Typed tags or a picked cover on another tab than the one saved: the editor stays open for them.</summary>
    private bool OthersLeft(TagTab saved) =>
        (saved != TagTab.Tags && (TagChanges().Count > 0 || _added.Any(n => n.Name.Trim().Length > 0 || n.Value.Length > 0)))
        || (saved != TagTab.Cover && CoverChanged);

    /// <summary>What other tabs hold while this tab's save runs: closing then asks first.</summary>
    public bool HasOtherChanges => OthersLeft(Tab);

    /// <summary>The save leaves the editor open: what another tab holds isn't saved yet.</summary>
    public bool StaysOpen { get; private set; }

    /// <summary>After a save with typed values left on another tab: the saved part is cleared, the files read again.</summary>
    private async Task AfterPartSaved(TagTab saved)
    {
        if (saved == TagTab.Cover)
            UndoCover();
        if (saved == TagTab.Tags)
        {
            foreach (var field in AllFields())
                field.Edited = null;
            Compilation.Reset();
            foreach (var tag in _added)
                Others.Remove(tag);
            _added.Clear();
        }
        var fresh = await _api.ReadTags(Ids);
        Files = Files.Select(f => fresh.FirstOrDefault(t => t.TrackId == f.Id) is { } t ? f with { Stamp = t.Stamp, FileName = t.FileName } : f).ToList();
        Tab = TagChanges().Count + _added.Count > 0 ? TagTab.Tags : TagTab.Cover;
        Changed();
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        Busy = true;
        Error = null;
        using var stop = new CancellationTokenSource();
        _ = ShowProgress(Tab switch { TagTab.Rename => SaveKind.Rename, TagTab.Cover => SaveKind.Cover, _ => SaveKind.Tags },
            Tab switch { TagTab.Rename => RenameCount, TagTab.Cover => Files.Count, TagTab.Names => NameChanges().Count, _ => TagChanges().Count }, stop.Token);
        var savedTab = Tab;
        StaysOpen = OthersLeft(savedTab);
        try
        {
            switch (Tab)
            {
                case TagTab.Tags or TagTab.Names:
                    var changes = Tab == TagTab.Tags ? TagChanges() : NameChanges();
                    var to = To == SaveTarget.Coral ? SaveTarget.Coral : SaveTarget.Files;
                    var result = await _api.SaveTags(changes, to);
                    if (Tab == TagTab.Names) _ = Remember(names: true, NamesTemplate);
                    if (!StaysOpen) _close();
                    _saved(result, TagSaveKind.Tags, only => _api.SaveTags(changes.Where(c => only.Contains(c.TrackId)).ToList(), SaveTarget.Coral, remember: false));
                    break;
                case TagTab.Rename:
                    var renamed = await _api.Rename(Ids, RenameTemplate);
                    _ = Remember(names: false, RenameTemplate);
                    if (!StaysOpen) _close();
                    _saved(renamed, TagSaveKind.Rename, null);
                    break;
                default:
                    var picture = _picture;
                    var name = _pictureName;
                    var ids = Ids;
                    var target = To;
                    var cover = picture is null ? await _api.RemoveCover(ids, target) : await _api.SaveCover(ids, picture, name, target);
                    if (!StaysOpen) _close();
                    _saved(cover, TagSaveKind.Cover, _ => picture is null ? _api.RemoveCover(ids, SaveTarget.Coral) : _api.SaveCover(ids, picture, name, SaveTarget.Coral));
                    break;
            }
            if (StaysOpen)
                await AfterPartSaved(savedTab);
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] tag editor save: {(int?)e.Status} {e.Message}");
            Error = e.Message;
        }
        finally
        {
            stop.Cancel();
            Busy = false;
        }
    }

    /// <summary>A template the user used goes first in their recent ones (ten at most).</summary>
    private async Task Remember(bool names, string template)
    {
        try
        {
            var s = await _api.TagEditorSettings();
            IReadOnlyList<string> Push(IReadOnlyList<string> list) => new[] { template }.Concat(list.Where(t => t != template)).Take(10).ToList();
            await _api.SaveTagEditorSettings(names ? s with { RecentNameTemplates = Push(s.RecentNameTemplates) } : s with { RecentRenameTemplates = Push(s.RecentRenameTemplates) });
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] tag editor settings: {e.Message}");
        }
    }
}

/// <summary>A file a save could not write: its name, why, and Save in Coral when that can still be done.</summary>
public sealed partial class NotSavedFile(FileResultDto result, bool canSaveInCoral, Func<NotSavedFile, Task> saveInCoral) : ObservableObject
{
    public Guid TrackId { get; } = result.TrackId;
    public string FileName { get; } = result.FileName;
    public string Reason { get; } = result.Reason ?? "";
    public bool CanSaveInCoral { get; } = canSaveInCoral;
    [RelayCommand] private Task SaveInCoral() => saveInCoral(this);
}

/// <summary>
/// After a save, the files that could not be saved (read-only, a type Coral cannot write, a drive that is gone): each
/// with its reason and Save in Coral. A file that is playing or in use is never among them: it counts as saved.
/// </summary>
public sealed partial class NotSavedDialog : ObservableObject
{
    /// <summary>The editor that stays open behind it: Done goes back to it.</summary>
    public object? Back { get; init; }

    public NotSavedDialog(IReadOnlyList<FileResultDto> failed, int saved, Func<IReadOnlyList<Guid>, Task>? saveInCoral)
    {
        Title = $"{ModelExtensions.Count(failed.Count, "file")} not saved";
        Body = saved > 0 ? $"{ModelExtensions.Count(saved, "file")} saved." : null;
        foreach (var f in failed)
        {
            Files.Add(new NotSavedFile(f, f.CanSaveInCoral && saveInCoral is not null, async file =>
            {
                try
                {
                    await saveInCoral!([file.TrackId]);
                    Files.Remove(file);
                }
                catch (CoralApiException e)
                {
                    Console.Error.WriteLine($"[Coral] save in Coral {file.TrackId}: {e.Message}");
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
    /// <summary>The system's window to choose a picture (the cover); set by the main window.</summary>
    public Func<Task<string?>>? PickPicture { get; set; }

    /// <summary>Edit tags (admins, online): the tag editor for a track, an album or a playlist.</summary>
    private MenuEntry? EditTagsEntry(Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks, string? name, Uri? cover) =>
        IsAdmin && !Offline ? new("Edit tags", Icons.Rename, () => _ = OpenTagEditor(tracks, name, cover)) : null;

    /// <summary>Reads the tracks' tags, the user's settings and where a cover may go, then opens the editor.</summary>
    public async Task OpenTagEditor(Func<Task<IReadOnlyList<SimpleTrackDto>>> load, string? name, Uri? cover)
    {
        if (Api is not { } api) return;
        try
        {
            var tracks = await load();
            if (tracks.Count == 0) return;
            var ids = tracks.Select(t => t.Id).ToList();
            var files = api.ReadTags(ids);
            var settings = api.TagEditorSettings();
            var targets = api.CoverTargets(ids);
            await Task.WhenAll(files, settings, targets);
            var art = cover ?? AlbumArt(tracks[0].Album.Id, "Original");
            var title = name ?? (tracks.Count == 1 ? tracks[0].Title : $"{tracks.Count} tracks");
            TagEditorDialog? dialog = null;
            dialog = new TagEditorDialog(api, title, art, files.Result, settings.Result, targets.Result.FolderOffered,
                // A save that ends after the editor closed must not close another one opened meanwhile
                () => { if (Modal == dialog) Modal = null; }, PickPicture, (result, kind, inCoral) => TagsSaved(result, kind, inCoral, art, dialog is { StaysOpen: true } ? dialog : null))
            {
                Dismiss = CloseModal,
                SavingElsewhere = (text, fraction) => SavingToast(dialog, text, fraction, art),
            };
            Modal = dialog;
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] edit tags: {(int?)e.Status} {e.Message}");
            if (e.Unreachable) GoOffline();
            else ShowToast(new ToastViewModel(cover, e.Message, null));
        }
    }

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
    /// <param name="back">The editor that stays open (typed values on another tab): Done goes back to it.</param>
    internal void TagsSaved(TagsSaveResultDto result, TagSaveKind kind, Func<IReadOnlyList<Guid>, Task<TagsSaveResultDto>>? inCoral, Uri? cover,
        TagEditorDialog? back = null)
    {
        SavedToast(result, kind, cover);
        var failed = result.Results.Where(r => r.Outcome == FileOutcome.NotSaved && r.Reason is { Length: > 0 }).ToList();
        if (failed.Count > 0)
            Modal = new NotSavedDialog(failed, result.Saved, inCoral is null ? null : async only => SavedToast(await inCoral(only), kind, cover)) { Back = back };
    }

    /// <summary>The page of an album the save emptied goes to the album its tracks are on now.</summary>
    private void FollowAlbums(TagsSaveResultDto result)
    {
        if (CurrentPage is AlbumPageViewModel page && result.AlbumMoves.FirstOrDefault(m => m.From == page.Id) is { } move)
            OpenAlbum(move.To);
    }

    private void SavedToast(TagsSaveResultDto result, TagSaveKind kind, Uri? cover)
    {
        FollowAlbums(result);
        LibraryChanged();
        if (result.Saved == 0) return;
        var text = kind switch
        {
            TagSaveKind.Rename => $"Renamed {ModelExtensions.Count(result.Saved, "file")}.",
            TagSaveKind.Cover => "Saved the cover.",
            _ => $"Saved {ModelExtensions.Count(result.Saved, "file")}.",
        };
        ShowToast(new ToastViewModel(cover, text, result.CanUndo ? () => UndoTagSave(cover) : null));
    }

    private async Task UndoTagSave(Uri? cover)
    {
        try
        {
            var result = await Api!.UndoTags();
            FollowAlbums(result);
            LibraryChanged();
            // A file that couldn't be put back says why (in use, no access, changed since); Undo can be tried again
            if (result.Results.FirstOrDefault(r => r.Outcome == FileOutcome.NotSaved) is { } failed)
                ShowToast(new ToastViewModel(cover, failed.Reason ?? "This file changed since.", null));
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] undo tags: {(int?)e.Status} {e.Message}");
            if (e.Unreachable) GoOffline();
            else ShowToast(new ToastViewModel(cover, e.Message, null));
        }
    }
}
