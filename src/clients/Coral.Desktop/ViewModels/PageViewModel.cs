using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

public enum NavSection { None, Home, Artists, Albums, Playlists, Downloads, Settings, Favourites, RecentlyPlayed, Search, Tracks, Mixes }

/// <summary>A row of the top bar's sort menu: a label, ticked when it's the current order.</summary>
public sealed partial class SortChoice(string label, bool selected, Action pick)
{
    public string Label { get; } = label;
    public bool IsSelected { get; } = selected;

    [RelayCommand]
    private void Pick() => pick();
}

/// <summary>The skeleton's row bars: varied widths, like titles.</summary>
public static class PageSkeleton
{
    public static IReadOnlyList<double> Rows { get; } = [140, 180, 220, 260, 164, 204, 244, 148];
}

/// <summary>A page in the content area. Loaded once when first shown; kept in the back/forward history.</summary>
/// <summary>The empty state for Downloaded only: title, body, and the pill that turns the filter off.</summary>
public sealed record FilterEmpty(string Title, string Pill);

public abstract partial class PageViewModel(ShellViewModel shell) : ObservableObject
{
    protected internal ShellViewModel Shell { get; } = shell;
    protected ICoralApi Api => Shell.Api!;

    /// <summary>The sidebar row this page belongs to.</summary>
    public virtual NavSection Section => NavSection.None;

    /// <summary>The page's own cover lights its Wash and pills; null follows the playing cover. The medium one, as on web: another size can give another colour.</summary>
    public virtual Uri? LightingCover => null;

    /// <summary>Whether the page draws the Wash behind its top.</summary>
    public virtual bool HasWash => true;

    /// <summary>The Wash as one colour fading evenly to the ground (the artist page), in place of the usual three steps.</summary>
    public virtual bool EvenWash => false;

    /// <summary>Whether back and forward return to where the page was scrolled (Search, the artist page).</summary>
    public virtual bool KeepsPlace => false;

    /// <summary>Where the page was scrolled when it was last shown (<see cref="KeepsPlace"/>).</summary>
    public double ScrollY { get; set; }

    /// <summary>How tall the Wash is: 640 (album, playlist), Home 520, artist 560, Queue and Discography 600.</summary>
    public virtual double WashHeight => 640;

    // MARK: Top-bar actions (sort, grid/list)

    /// <summary>The page's sort orders, first is the default; empty hides the sort button.</summary>
    public virtual IReadOnlyList<string> SortOrders => [];
    public virtual bool HasSort => SortOrders.Count > 0;

    /// <summary>Whether the top bar shows the grid/list switch.</summary>
    public virtual bool HasViewSwitch => false;

    /// <summary>Whether the top bar shows the "New playlist" pill (Playlists).</summary>
    public virtual bool HasNewPlaylist => false;

    [ObservableProperty] private string? _sort;
    [ObservableProperty] private bool _listView;

    public virtual IReadOnlyList<SortChoice> SortChoices =>
        SortOrders.Select(o => new SortChoice(o, o == CurrentSort, () => Sort = o)).ToList();

    /// <summary>A picked order the page no longer offers (the server went away) doesn't count.</summary>
    public virtual string CurrentSort => (Sort is { } s && SortOrders.Contains(s) ? s : RememberedSort) ?? SortOrders.FirstOrDefault() ?? "";

    /// <summary>By the music files' own dates, newest first (Albums and Tracks).</summary>
    protected const string RecentlyModified = "Recently modified";

    /// <summary>The key a screen's sort order is remembered under (one per kind of page).</summary>
    protected virtual string SortKey => GetType().Name;

    /// <summary>The order last picked on this kind of page, also when the page doesn't offer it now.</summary>
    protected string? SavedSort => Shell.Prefs.Sorts?.GetValueOrDefault(SortKey);

    /// <summary>Sort orders that were renamed: the old name, as remembered, and the one it is now.</summary>
    protected virtual IReadOnlyDictionary<string, string> RenamedSorts { get; } = new Dictionary<string, string>();

    /// <summary>The order last picked on this kind of page (under its new name if renamed), if it still offers it.</summary>
    private string? RememberedSort =>
        SavedSort is { } s && (RenamedSorts.GetValueOrDefault(s) ?? s) is var current
            && SortOrders.Contains(current) ? current : null;

    partial void OnSortChanged(string? value)
    {
        OnPropertyChanged(nameof(SortChoices));
        OnPropertyChanged(nameof(CurrentSort));
        if (value is not null && SavedSort != value)
        {
            var sorts = new Dictionary<string, string>(Shell.Prefs.Sorts ?? new Dictionary<string, string>()) { [SortKey] = value };
            Shell.SavePrefs(Shell.Prefs with { Sorts = sorts });
        }
        Resort();
    }

    partial void OnListViewChanged(bool value) => Resort();

    [RelayCommand] private void ShowGrid() => ListView = false;
    [RelayCommand] private void ShowList() => ListView = true;

    // MARK: Downloaded only

    /// <summary>The screen's key for its remembered Downloaded only switch; null where it doesn't apply.</summary>
    public virtual string? FilterKey => null;

    /// <summary>Remote-server mode only (there are downloads).</summary>
    public bool HasDownloadedOnly => FilterKey is not null && Shell.HasDownloads;

    /// <summary>Lists only what's on this computer; per screen, remembered, online too.</summary>
    public bool DownloadedOnly
    {
        get => HasDownloadedOnly && Shell.Prefs.DownloadedOnly?.Contains(FilterKey!) == true;
        set
        {
            if (!HasDownloadedOnly || value == DownloadedOnly) return;
            var keys = (Shell.Prefs.DownloadedOnly ?? []).Where(k => k != FilterKey).ToList();
            if (value) keys.Add(FilterKey!);
            Shell.SavePrefs(Shell.Prefs with { DownloadedOnly = keys });
            OnPropertyChanged();
            OnPropertyChanged(nameof(SortLabel));
            Resort();
        }
    }

    [RelayCommand] private void ToggleDownloadedOnly() => DownloadedOnly = !DownloadedOnly;

    /// <summary>
    /// Downloaded only left nothing to show (same as iOS): the empty state with a pill that
    /// turns the filter off. Null otherwise.
    /// </summary>
    [ObservableProperty] private FilterEmpty? _filteredOut;

    /// <summary>The page's own copy when Downloaded only hides everything ("albums", "artists", "playlists").</summary>
    /// <param name="total">Before filtering: an empty library keeps its own empty state.</param>
    protected void FilterResult(int shown, int total, string things) =>
        FilteredOut = DownloadedOnly && shown == 0 && total > 0
            ? new FilterEmpty("Nothing downloaded yet", $"Show all {things}")
            : null;

    [RelayCommand] private void ShowEverything() => DownloadedOnly = false;

    /// <summary>The sort button's accessible name.</summary>
    public string SortLabel => DownloadedOnly ? "Sort and filter, Downloaded only on" : HasDownloadedOnly ? "Sort and filter" : "Sort";

    /// <summary>Whether a row passes the Downloaded only filter.</summary>
    protected bool Shows(MenuTarget? target) =>
        !DownloadedOnly || DownloadMarks.Of(target) is { } r && Shell.Downloads.HasLocal(r.Scope, r.Id);

    /// <summary>The sort order or the view changed: rebuild what's shown.</summary>
    public virtual void Resort()
    {
    }

    /// <summary>The card columns changed (the window, the sidebar or the Up next panel). The grids lay themselves out.</summary>
    public virtual void ColumnsChanged()
    {
    }

    /// <summary>The content column's width changed (a dragged bar, the window), whether or not the card columns did.</summary>
    public virtual void WidthChanged()
    {
    }

    // MARK: Loading and errors

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowContent))] private string? _error;

    /// <summary>Still loading after 300ms (a faster load shows nothing): the spinner or the skeleton.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowContent), nameof(ShowSkeleton), nameof(ShowSpinner))]
    private bool _showLoading;

    /// <summary>A page never cached, offline, offers Downloads beside Try again.</summary>
    [ObservableProperty] private bool _showDownloadsButton;

    [RelayCommand] private void OpenDownloads() => Shell.GoDownloadsCommand.Execute(null);

    /// <summary>Try again is running: the pill reads "Trying…".</summary>
    [ObservableProperty] private bool _retrying;

    /// <summary>The h1 the loading and error states keep (empty for pages titled by what they show).</summary>
    public virtual string Heading => "";

    /// <summary>Album, artist and playlist load behind a skeleton of their header and rows.</summary>
    public virtual bool HasSkeleton => false;

    /// <summary>
    /// What a page fetches after it counts as loaded (the album's Sonically similar and More by, Home's analysis card).
    /// </summary>
    public Task Extras
    {
        get;
        protected set
        {
            field = value;
            value.Forget($"{GetType().Name}'s extras");
        }
    } = Task.CompletedTask;

    /// <summary>The line beside the spinner (Home: "Loading your library…"); null shows no spinner.</summary>
    public virtual string? LoadingText => null;

    public bool ShowContent => !ShowLoading && Error is null;
    public bool ShowSkeleton => ShowLoading && HasSkeleton;
    public bool ShowSpinner => ShowLoading && !HasSkeleton && LoadingText is not null;

    private bool _loaded;
    private bool _everLoaded;

    public async Task EnsureLoaded()
    {
        if (_loaded)
        {
            if (Stale) await Refresh();
            return;
        }
        _loaded = true;
        NoteLoad();
        var api = Shell.Api;
        IsLoading = true;
        RevealLoading().Forget();
        try
        {
            await Load();
            _everLoaded = true;
            Error = null;
        }
        catch (OperationCanceledException)
        {
            _loaded = false;
        }
        catch (Exception e)
        {
            Guard.Log($"load {GetType().Name}", e);
            _loaded = false;
            // The library was closed meanwhile (switched or signed out): its failure says nothing about the new one.
            if (Shell.Api != api) return;
            // A page that's showing keeps what it has; the failure goes to the shell (the offline card).
            if (_everLoaded) Shell.Failed(e);
            else ShowError(e);
        }
        finally
        {
            IsLoading = false;
            ShowLoading = false;
        }
    }

    /// <summary>The page has nothing to show: the error takes its place, with Try again.</summary>
    protected void ShowError(Exception e)
    {
        var unreachable = e is CoralApiException { Unreachable: true };
        // The library on this computer: its server stopped (a Coral server on the same data folder). The shell's
        // watch starts the built-in one, then reloads this page.
        if (unreachable && Shell.UsesThisComputer) Shell.GoOffline();
        Error = Guard.Text(e);
        ShowDownloadsButton = unreachable && Shell.HasDownloads;
    }

    private async Task RevealLoading()
    {
        await Task.Delay(300);
        // Try again keeps the error showing ("Trying…") rather than switching to the spinner.
        if (IsLoading && !_everLoaded && Error is null) ShowLoading = true;
    }

    // Can't fail: EnsureLoaded logs every error and the page shows it.
    [RelayCommand]
    private async Task TryAgain()
    {
        Retrying = true;
        try
        {
            await Reload();
        }
        finally
        {
            Retrying = false;
        }
    }

    protected abstract Task Load();

    // MARK: Refresh in place

    /// <summary>
    /// The page shows music from the library: it loads again, in place, when the library changed (<see cref="Refresh"/>).
    /// Its Load must fetch first and then change the page, and be able to run more than once.
    /// </summary>
    public virtual bool ShowsLibrary => false;

    /// <summary>How long a page counts as fresh when the window gets focus again.</summary>
    protected virtual TimeSpan FreshFor => TimeSpan.FromSeconds(30);
    /// <summary>For pages that fetch the whole library: the hub tells them of changes, focus is only a safety net.</summary>
    protected static TimeSpan WholeLibraryFreshFor { get; } = TimeSpan.FromMinutes(5);

    /// <summary>False while the user is changing the page (dragging a row).</summary>
    protected virtual bool CanRefresh => true;

    /// <summary><see cref="ShellViewModel.LibraryVersion"/> when the last load started; -1 after a refresh that failed.</summary>
    private int _libraryVersion;
    private DateTime _loadedAt;
    private bool _refreshing;

    /// <summary>What the page shows changed since its last load started: it loads again when it shows.</summary>
    protected virtual bool Stale => ShowsLibrary && _libraryVersion != Shell.LibraryVersion;
    internal bool IsFresh => !Stale && Age < FreshFor;
    /// <summary>The time since the last load started.</summary>
    internal TimeSpan Age => Shell.Now() - _loadedAt;

    private void NoteLoad()
    {
        _libraryVersion = Shell.LibraryVersion;
        _loadedAt = Shell.Now();
    }

    /// <summary>What a refresh loads; Search compares first.</summary>
    protected virtual Task LoadAgain() => Load();

    /// <summary>
    /// Loads again behind the page: no spinner or skeleton, and the scroll position, focus and rows stay. A failure
    /// leaves the page as it is, and the next visit or focus tries again.
    /// </summary>
    public async Task Refresh()
    {
        if (!ShowsLibrary || !_everLoaded || IsLoading || _refreshing || !CanRefresh) return;
        if (Error is not null || Shell.Offline || Shell.Api is null) return;
        _refreshing = true;
        try
        {
            do
            {
                NoteLoad();
                await LoadAgain();
            } while (Stale && Shell.CurrentPage == this); // the library changed again meanwhile
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _libraryVersion = -1;
            Guard.Log($"refresh {GetType().Name}", e);
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>Loads again (Try again, a playlist that changed).</summary>
    public Task Reload()
    {
        _loaded = false;
        return EnsureLoaded();
    }

    /// <summary>The page's cover became known after loading: relight its Wash if it's still on screen.</summary>
    protected void Relight()
    {
        if (Shell.CurrentPage == this) Shell.Lighting?.SetPage(LightingCover, HasWash);
    }

    /// <summary>The player's queue or playing track changed.</summary>
    public virtual void PlayerChanged()
    {
    }
}
