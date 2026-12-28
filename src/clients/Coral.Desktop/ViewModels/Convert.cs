using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A preset in the list at the left.</summary>
public sealed partial class PresetRow(ConvertPreset preset, bool on, Action pick)
{
    public ConvertPreset Preset { get; } = preset;
    public string Name => Preset.Label;
    public bool On { get; } = on;
    [RelayCommand] private void Pick() => pick();
}

/// <summary>
/// Convert › More: the presets at the left, everything the picked one sets at the right, and the new name of every track.
/// A change to a preset is kept at once, as in Settings.
/// </summary>
/// <param name="save">Keeps the presets.</param>
/// <param name="convert">Starts with the picked preset.</param>
/// <param name="at">The preset that is picked first.</param>
public sealed partial class ConvertDialog(IReadOnlyList<ConvertTrackDto> tracks, IReadOnlyList<ConvertPreset> presets, Action<IReadOnlyList<ConvertPreset>> save,
    Action<ConvertPreset> convert, int at = 0) : ObservableObject
{
    /// <summary>How many new names show before Show all.</summary>
    private const int FirstNames = 4;

    private List<ConvertPreset> _presets = [.. presets];
    private int _at = at;

    /// <summary>Opens the system's window for a folder.</summary>
    public Func<Task<string?>>? PickFolder { get; init; }
    /// <summary>A preset is gone: which one, and its place in the list.</summary>
    public Action<ConvertPreset, int>? Deleted { get; init; }

    public string Title { get; } = $"Convert {ModelExtensions.Count(tracks.Count, "track")}";

    public IReadOnlyList<PresetRow> Presets => _presets.Select((p, i) => new PresetRow(p, i == _at, () => PickAt(i))).ToList();
    private ConvertPreset Preset => _presets[_at];

    private void PickAt(int index)
    {
        _at = index;
        Show();
    }

    /// <summary>Everything at the right is another preset's now.</summary>
    private void Show()
    {
        _names = null;
        OnPropertyChanged(string.Empty);
        ConvertCommand.NotifyCanExecuteChanged();
    }

    private bool CanConvert => !TemplateIsWrong;

    [RelayCommand(CanExecute = nameof(CanConvert))]
    private void Convert() => convert(Preset);

    private void Set(ConvertPreset preset)
    {
        if (preset == Preset) return;
        _presets[_at] = preset;
        save(_presets);
        Show();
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
    public IReadOnlyList<MenuEntry> FolderMenu() =>
    [
        new("Ask each time", null, () => Set(Preset with { Folder = null })) { Checked = Preset.Folder is null },
        new("Choose folder…", null, () => ChooseFolder().Forget()) { Checked = Preset.Folder is not null },
    ];

    private async Task ChooseFolder()
    {
        if (PickFolder is { } pick && await pick() is { } folder) Set(Preset with { Folder = folder });
    }

    public string Template { get => Preset.Template; set => Set(Preset with { Template = value }); }
    /// <summary>What is wrong with the template, else how to write optional tags.</summary>
    public string TemplateNote => ConvertNames.TemplateError(Preset.Template) ?? "{album?} can be empty. {track? - } adds “ - ” only after a number.";
    public bool TemplateIsWrong => ConvertNames.TemplateError(Preset.Template) is not null;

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
    private IReadOnlyList<NewNameLine>? _names;
    private IReadOnlyList<NewNameLine> AllNewNames => _names ??= TemplateIsWrong ? [] : Lines(ConvertNames.For(Preset, tracks));

    /// <summary>The tracks with a problem, then each folder with its names.</summary>
    private static IReadOnlyList<NewNameLine> Lines(IReadOnlyList<ConvertName> names) =>
    [
        .. names.Where(n => n.Problem is not null).Select(n => new NewNameLine(n.Track.FileName, n.Problem!, Changes: false, Needs: true)),
        .. names.Where(n => n.Problem is null).GroupBy(n => n.Folder)
            .SelectMany(g => g.Select((n, i) => new NewNameLine(n.Name, n.Track.FileName, Changes: true, Folder: i == 0 && g.Key.Length > 0 ? g.Key : null))),
    ];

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
        save(_presets);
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
        var at = index < _at || _at == _presets.Count - 1 ? _at - 1 : _at;
        _presets.RemoveAt(index);
        save(_presets);
        PickAt(at);
        Deleted?.Invoke(preset, index);
    }

    /// <summary>Undo of a delete: the preset comes back among the ones there are now, and the picked one stays picked.</summary>
    public void PutBack(ConvertPreset preset, int index)
    {
        index = Math.Min(index, _presets.Count);
        _presets.Insert(index, preset);
        save(_presets);
        PickAt(index <= _at ? _at + 1 : _at);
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
    private readonly Converter _converter = new();
    /// <summary>Every conversion of this session, running or waiting: they end with it.</summary>
    private CancellationTokenSource _conversions = new();

    private IReadOnlyList<ConvertPreset> ConvertPresets => Prefs.ConvertPresets ?? ConvertPreset.ReadyMade;

    private void SaveConvertPresets(IReadOnlyList<ConvertPreset> presets) => SavePrefs(Prefs with { ConvertPresets = presets.ToList() });

    /// <summary>Convert ›: the presets, the last used first; a click starts. More… opens the window.</summary>
    private MenuEntry ConvertEntry(Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks) => new("Convert", Icons.Convert)
    {
        Greyed = Offline,
        Children =
        [
            .. ConvertPresets.Select(p => new MenuEntry(p.Label, null, () => ConvertTracks(tracks, p).Forget()) { Greyed = Offline }),
            MenuEntry.Separator,
            new("More…", null, () => ConvertTracks(tracks, null).Forget()) { Greyed = Offline },
        ],
    };

    /// <param name="preset">Null: the window opens to pick one. It also opens for a preset whose template is wrong, and says why.</param>
    public Task ConvertTracks(Func<Task<IReadOnlyList<SimpleTrackDto>>> load, ConvertPreset? preset) => Guarded(async () =>
    {
        if (Offline)
        {
            ShowToast(new ToastViewModel(null, "Can’t convert offline.", null) { Icon = Icons.CloudOff });
            return;
        }
        if (Api is not { } api) return;
        var ids = (await load()).Select(t => t.Id).Distinct().ToList();
        if (ids.Count == 0) return;
        if (preset is not null && ConvertNames.TemplateError(preset.Template) is null)
        {
            await StartConverting(api, ids, preset);
            return;
        }
        var tracks = await api.ConvertTracks(ids, []);
        if (Api != api) return;
        Modal = new ConvertDialog(tracks, ConvertPresets, SaveConvertPresets, picked =>
        {
            Modal = null;
            Guarded(() => StartConverting(api, ids, picked)).Forget();
        }, Math.Max(0, ConvertPresets.ToList().FindIndex(p => p == preset)))
        {
            PickFolder = PickFolder,
            Deleted = (gone, index) => ShowToast(new ToastViewModel(null, $"{gone.Label} deleted", () =>
            {
                PutBack(gone, index);
                return Task.CompletedTask;
            }) { Icon = Icons.Trash }),
        };
    });

    /// <summary>The toast can outlive its window: into the open window's list, or else the saved one, as they are now.</summary>
    private void PutBack(ConvertPreset preset, int index)
    {
        for (var open = Modal; open is not null; open = (open as IDialogOver)?.Back)
        {
            if (open is not ConvertDialog dialog) continue;
            dialog.PutBack(preset, index);
            return;
        }
        var presets = ConvertPresets.ToList();
        presets.Insert(Math.Min(index, presets.Count), preset);
        SaveConvertPresets(presets);
    }

    /// <summary>The folder, the names, and the question when some files are there already. Then the converter has it.</summary>
    private async Task StartConverting(ICoralApi api, IReadOnlyList<Guid> ids, ConvertPreset preset)
    {
        // Last used first
        SaveConvertPresets([preset, .. ConvertPresets.Where(p => p != preset)]);
        if (preset.Folder is not { } folder)
        {
            if (PickFolder is not { } pick || await pick() is not { } picked) return;
            folder = picked;
        }
        // A folder that has gone (a stick pulled out) is never made again, on whatever is there now
        if (!await Task.Run(() => Directory.Exists(folder)))
        {
            ShowToast(new ToastViewModel(null, Converter.NoFolder, null) { Icon = Icons.Folder });
            return;
        }
        var tracks = await api.ConvertTracks(ids, preset.OtherFilePatterns);
        var names = ConvertNames.For(preset, tracks);
        var made = names.Where(n => n.Problem is null).ToList();
        var exist = preset.Existing == ExistingFile.Ask ? await Task.Run(() => made.Count(n => File.Exists(n.PathIn(folder)))) : 0;
        if (Api != api) return;
        if (exist == 0)
        {
            RunConversion(new ConvertJob(api, preset, folder, names)).Forget();
            return;
        }
        void Go(ExistingFile existing)
        {
            Modal = null;
            RunConversion(new ConvertJob(api, preset with { Existing = existing }, folder, names)).Forget();
        }
        Modal = new FilesExistDialog(exist, made.Count, () => Go(ExistingFile.Skip), () => Go(ExistingFile.Replace));
    }

    private async Task RunConversion(ConvertJob job)
    {
        var session = _conversions.Token;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(session);
        ToastViewModel? shown = null;
        // Another toast shows for its time; the next finished file brings this one back
        void Progress(int done) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (stop.IsCancellationRequested || Toast is not null && Toast != shown) return;
            ShowToast(shown = new ToastViewModel(null, $"Converting · {done} of {job.Names.Count}", null)
            {
                Icon = Icons.Convert, Sticky = true, Progress = (double)done / job.Names.Count, Pill = "Cancel", PillAction = stop.Cancel, QuietPill = true,
            });
        });
        var result = await _converter.Run(job, Progress, stop.Token);
        if (session.IsCancellationRequested) return;
        await stop.CancelAsync(); // no progress after the end
        if (Toast == shown) Toast = null;
        var open = result.First is { } first ? () => FileReveal.Show(first) : (Action?)null;
        var text = $"{ModelExtensions.Count(result.Made, "file")} converted.";
        if (result.Failed.Count > 0 && !result.Stopped)
            Modal = new NotSavedDialog(result.Failed, result.Made, null, "converted") { Back = Modal };
        else
            ShowToast(new ToastViewModel(null, result.Stopped ? $"Stopped. {text}" : result.Skipped > 0 ? $"{text} {result.Skipped:N0} skipped." : text, null)
            {
                Icon = Icons.Convert, Pill = open is null ? null : "Open folder", PillAction = open, QuietPill = true,
            });
        if (job.Preset.OpenFolder && !result.Stopped) open?.Invoke();
    }

    /// <summary>The session is over: its conversions stop, also the waiting ones.</summary>
    private void StopConversions()
    {
        _conversions.Cancel();
        _conversions = new();
    }
}
