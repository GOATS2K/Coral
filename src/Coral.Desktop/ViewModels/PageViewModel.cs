using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

public enum NavSection { None, Home, Artists, Albums, Playlists }

/// <summary>A row of the top bar's sort menu (iOS R32 glass menu): a label, ticked when it's the current order.</summary>
public sealed partial class SortChoice(string label, bool selected, Action pick)
{
    public string Label { get; } = label;
    public bool IsSelected { get; } = selected;

    [RelayCommand]
    private void Pick() => pick();
}

/// <summary>A page in the content area. Loaded once when first shown; kept in the back/forward history.</summary>
public abstract partial class PageViewModel(ShellViewModel shell) : ObservableObject
{
    protected ShellViewModel Shell { get; } = shell;
    protected ICoralApi Api => Shell.Api!;

    /// <summary>The sidebar row this page belongs to.</summary>
    public virtual NavSection Section => NavSection.None;

    /// <summary>The page's own cover lights its Wash and pills; null follows the playing cover.</summary>
    public virtual Uri? LightingCover => null;

    /// <summary>Whether the page draws the Wash behind its top.</summary>
    public virtual bool HasWash => true;

    // MARK: Top-bar actions (W3: sort, grid/list)

    /// <summary>The page's sort orders, first is the default; empty hides the sort button.</summary>
    public virtual IReadOnlyList<string> SortOrders => [];
    public bool HasSort => SortOrders.Count > 0;

    /// <summary>Whether the top bar shows the grid/list switch.</summary>
    public virtual bool HasViewSwitch => false;

    [ObservableProperty] private string? _sort;
    [ObservableProperty] private bool _listView;

    public IReadOnlyList<SortChoice> SortChoices =>
        SortOrders.Select(o => new SortChoice(o, o == CurrentSort, () => Sort = o)).ToList();

    public string CurrentSort => Sort ?? SortOrders.FirstOrDefault() ?? "";

    partial void OnSortChanged(string? value)
    {
        OnPropertyChanged(nameof(SortChoices));
        OnPropertyChanged(nameof(CurrentSort));
        Resort();
    }

    partial void OnListViewChanged(bool value) => Resort();

    [RelayCommand] private void ShowGrid() => ListView = false;
    [RelayCommand] private void ShowList() => ListView = true;

    /// <summary>The sort order, the view or the card columns changed: rebuild what's shown.</summary>
    public virtual void Resort()
    {
    }

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _error;

    private bool _loaded;

    public async Task EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        IsLoading = true;
        Error = null;
        try
        {
            await Load();
        }
        catch (CoralApiException e)
        {
            Error = e.Message;
            _loaded = false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected abstract Task Load();

    /// <summary>The page's cover became known after loading: relight its Wash if it's still on screen.</summary>
    protected void Relight()
    {
        if (Shell.CurrentPage == this) Shell.Lighting?.SetPage(LightingCover);
    }

    /// <summary>The player's queue or playing track changed.</summary>
    public virtual void PlayerChanged()
    {
    }
}
