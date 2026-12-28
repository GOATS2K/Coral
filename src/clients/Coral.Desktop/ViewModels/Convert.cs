using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

public enum ConvertFormat { Mp3, Aiff, Wav, Flac, Alac, Aac }

/// <summary>What happens to a track whose file is in the folder already.</summary>
public enum ExistingFile { Ask, Skip, Replace }

/// <summary>Everything a preset sets. The app keeps the presets in the order they were last used.</summary>
/// <param name="Vbr">MP3: the VBR level, 0 for V0. Null: <paramref name="Bitrate"/> counts.</param>
/// <param name="Bitrate">MP3 and AAC, in kbps.</param>
/// <param name="Bits">AIFF, WAV, FLAC and ALAC: 16 or 24. Null: as the source.</param>
/// <param name="CopyLossy">A source that is lossy already keeps its audio and its format.</param>
/// <param name="Folder">Null: ask each time.</param>
/// <param name="OtherFiles">Files to copy from the source's folder ("*.jpg"). Empty: none.</param>
/// <param name="Id3">MP3 and AIFF: ID3v2.3 or 2.4.</param>
public sealed record ConvertPreset(string Name, ConvertFormat Format, int? Vbr = null, int? Bitrate = null, int? Bits = null, bool CopyLossy = true,
    string? Folder = null, string Template = "{track? - }{artist} - {title}", ExistingFile Existing = ExistingFile.Ask, bool Tags = true, bool Cover = true,
    int Id3 = 3, string OtherFiles = "", bool OpenFolder = false)
{
    /// <summary>What Coral starts with. All of them can be changed and deleted.</summary>
    public static readonly IReadOnlyList<ConvertPreset> ReadyMade =
    [
        new("MP3 V0", ConvertFormat.Mp3, Vbr: 0),
        new("MP3 320", ConvertFormat.Mp3, Bitrate: 320),
        new("AIFF", ConvertFormat.Aiff),
        new("WAV", ConvertFormat.Wav),
        new("FLAC", ConvertFormat.Flac),
        new("AAC 256", ConvertFormat.Aac, Bitrate: 256),
    ];
}

/// <summary>A preset in the list at the left.</summary>
public sealed partial class PresetRow(ConvertPreset preset, bool on, Action pick)
{
    public ConvertPreset Preset { get; } = preset;
    public string Name => Preset.Name;
    public bool On { get; } = on;
    [RelayCommand] private void Pick() => pick();
}

/// <summary>
/// Convert › More: the presets at the left, everything the picked one sets at the right, and the new name of every track.
/// A change to a preset is kept at once, as in Settings.
/// </summary>
/// <param name="count">How many tracks to convert.</param>
/// <param name="names">Every track's new name with a preset, the ones with a problem first.</param>
public sealed partial class ConvertDialog(int count, IReadOnlyList<ConvertPreset> presets, Func<ConvertPreset, IReadOnlyList<NewNameLine>> names) : ObservableObject
{
    /// <summary>How many new names show before Show all.</summary>
    private const int FirstNames = 4;

    private List<ConvertPreset> _presets = [.. presets];
    private int _at;

    public string Title { get; } = $"Convert {ModelExtensions.Count(count, "track")}";

    public IReadOnlyList<PresetRow> Presets => _presets.Select((p, i) => new PresetRow(p, i == _at, () => PickAt(i))).ToList();
    private ConvertPreset Preset => _presets[_at];

    private void PickAt(int index)
    {
        _at = index;
        OnPropertyChanged(string.Empty);
    }

    private void Set(ConvertPreset preset)
    {
        if (preset == Preset) return;
        _presets[_at] = preset;
        OnPropertyChanged(string.Empty);
    }

    public string Name { get => Preset.Name; set => Set(Preset with { Name = value }); }

    // MARK: Format

    public IReadOnlyList<Choice> Formats => Enum.GetValues<ConvertFormat>().Select(f => new Choice(f.ToString().ToUpperInvariant(), f == Preset.Format, () => PickFormat(f))).ToList();

    private void PickFormat(ConvertFormat format) => Set(Preset with
    {
        Format = format,
        Vbr = format == ConvertFormat.Mp3 ? 0 : null,
        Bitrate = format == ConvertFormat.Aac ? 256 : null,
        Bits = null,
    });

    /// <summary>MP3 and AAC lose quality, so they have one to pick. The others have a bit depth.</summary>
    private bool IsLossy => Preset.Format is ConvertFormat.Mp3 or ConvertFormat.Aac;
    public string QualityLabel => IsLossy ? "Quality" : "Bit depth";
    public string Quality => Preset switch
    {
        { Vbr: { } level } => $"V{level}",
        { Bitrate: { } kbps } => $"{kbps} kbps",
        { Bits: { } bits } => $"{bits}-bit",
        _ => "Same as source",
    };

    public IReadOnlyList<MenuEntry> QualityMenu()
    {
        MenuEntry Row(string label, string? detail, ConvertPreset to) => new(label, null, () => Set(to)) { Detail = detail, Checked = to == Preset };
        MenuEntry Kbps(int kbps) => Row($"{kbps} kbps", null, Preset with { Vbr = null, Bitrate = kbps });
        return Preset.Format switch
        {
            // The averages LAME gives for V0 to V4
            ConvertFormat.Mp3 =>
            [
                .. new[] { 245, 225, 190, 175, 165 }.Select((kbps, level) => Row($"V{level}", $"about {kbps} kbps", Preset with { Vbr = level, Bitrate = null })),
                MenuEntry.Separator,
                .. new[] { 320, 256, 192, 128 }.Select(Kbps),
            ],
            ConvertFormat.Aac => new[] { 320, 256, 192, 128 }.Select(Kbps).ToList(),
            _ => [Row("Same as source", null, Preset with { Bits = null }), Row("16-bit", null, Preset with { Bits = 16 }), Row("24-bit", null, Preset with { Bits = 24 })],
        };
    }

    public string Lossy => Preset.CopyLossy ? "Copy" : "Convert";
    public IReadOnlyList<MenuEntry> LossyMenu() => Options([true, false], Preset.CopyLossy, copy => copy ? "Copy" : "Convert", copy => Preset with { CopyLossy = copy });

    // MARK: Files

    public string Folder => Preset.Folder ?? "Ask each time";
    /// <param name="choose">Opens the system's window for folders.</param>
    public IReadOnlyList<MenuEntry> FolderMenu(Action choose) =>
    [
        new("Ask each time", null, () => Set(Preset with { Folder = null })) { Checked = Preset.Folder is null },
        new("Choose folder…", null, choose) { Checked = Preset.Folder is not null },
    ];

    public void UseFolder(string folder) => Set(Preset with { Folder = folder });

    public string Template { get => Preset.Template; set => Set(Preset with { Template = value }); }

    private static readonly IReadOnlyList<ReadyTemplate> ReadyTemplates =
    [
        new("Number, artist, title", "{track? - }{artist} - {title}"),
        new("Artist and title", "{artist} - {title}"),
        new("Year and album folder", "{year?} - {album?}/{track? - }{artist} - {title}"),
        new("Artist and album folder", "{albumartist}/{album}/{track? - }{title}"),
    ];

    public IReadOnlyList<MenuEntry> TemplatesMenu() =>
        ReadyTemplates.Select(r => new MenuEntry(r.Label, null, () => Template = r.Template) { Detail = r.Template }).ToList();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NewNames), nameof(HasMoreNames))] private bool _allNames;
    private IReadOnlyList<NewNameLine> AllNewNames => names(Preset);
    /// <summary>Every name that has a problem, then the first ones. Show all shows the rest.</summary>
    public IReadOnlyList<NewNameLine> NewNames => AllNames ? AllNewNames : [.. AllNewNames.Where(n => n.Needs), .. AllNewNames.Where(n => !n.Needs).Take(FirstNames)];
    public bool HasMoreNames => NewNames.Count < AllNewNames.Count;
    public string ShowAllLabel => $"Show all {AllNewNames.Count}";
    [RelayCommand] private void ShowAll() => AllNames = true;

    public string Existing => Preset.Existing.ToString();
    public IReadOnlyList<MenuEntry> ExistingMenu() => Options(Enum.GetValues<ExistingFile>(), Preset.Existing, x => x.ToString(), x => Preset with { Existing = x });

    public string OtherFiles { get => Preset.OtherFiles; set => Set(Preset with { OtherFiles = value }); }
    public bool OpenFolder { get => Preset.OpenFolder; set => Set(Preset with { OpenFolder = value }); }

    // MARK: Tags

    public bool Tags { get => Preset.Tags; set => Set(Preset with { Tags = value }); }
    public bool Cover { get => Preset.Cover; set => Set(Preset with { Cover = value }); }
    /// <summary>WAV always gets 2.3. FLAC, ALAC and AAC files have tags of their own kind.</summary>
    public bool HasId3 => Preset.Format is ConvertFormat.Mp3 or ConvertFormat.Aiff;
    public string Id3 => $"2.{Preset.Id3}";
    public IReadOnlyList<MenuEntry> Id3Menu() => Options([3, 4], Preset.Id3, v => $"2.{v}", v => Preset with { Id3 = v });

    private IReadOnlyList<MenuEntry> Options<T>(IEnumerable<T> all, T now, Func<T, string> label, Func<T, ConvertPreset> with) =>
        all.Select(x => new MenuEntry(label(x), null, () => Set(with(x))) { Checked = Equals(x, now) }).ToList();

    // MARK: The list of presets

    /// <summary>New preset: MP3 V0 with a name to type over.</summary>
    [RelayCommand]
    private void New() => Add(ConvertPreset.ReadyMade[0] with { Name = "New preset" });

    private void Add(ConvertPreset preset)
    {
        _presets.Add(preset);
        PickAt(_presets.Count - 1);
    }

    /// <summary>A preset's menu. The last preset stays.</summary>
    public IReadOnlyList<MenuEntry> PresetMenu(PresetRow row) =>
    [
        new("Copy", Icons.Plus, () => Add(row.Preset with { Name = $"{row.Name} copy" })),
        MenuEntry.Separator,
        new("Delete", Icons.Trash, _presets.Count == 1 ? null : () => Delete(row.Preset)) { Destructive = true },
    ];

    private void Delete(ConvertPreset preset)
    {
        var index = _presets.IndexOf(preset);
        _presets = [.. _presets.Where(p => p != preset)];
        PickAt(index < _at || _at == _presets.Count ? _at - 1 : _at);
    }
}

/// <summary>Ask: some of the new files are in the folder already.</summary>
public sealed partial class FilesExistDialog(int exist, int total, Action skip, Action replace)
{
    public string Title { get; } = $"{ModelExtensions.Count(exist, "file")} exist{(exist == 1 ? "s" : "")} already";
    public string Body { get; } = $"Skip makes {(total == exist ? "no files" : $"the other {total - exist}")}. Replace makes all {total}.";
    [RelayCommand] private void Skip() => skip();
    [RelayCommand] private void Replace() => replace();
}

public sealed partial class ShellViewModel
{
    private readonly IReadOnlyList<ConvertPreset> _convertPresets = ConvertPreset.ReadyMade;

    /// <summary>Convert ›: the presets, the last used first; a click starts. More… opens the window.</summary>
    private MenuEntry ConvertEntry() => new("Convert", Icons.Convert)
    {
        Greyed = Offline,
        // Design only: the picks do their work after approval
        Children = [.. _convertPresets.Select(p => new MenuEntry(p.Name, null, () => { })), MenuEntry.Separator, new("More…", null, () => { })],
    };
}
