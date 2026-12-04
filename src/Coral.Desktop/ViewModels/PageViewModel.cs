using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

public enum NavSection { None, Home, Artists, Albums, Playlists }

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

    /// <summary>The player's queue or playing track changed.</summary>
    public virtual void PlayerChanged()
    {
    }
}
