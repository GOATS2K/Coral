using Avalonia.Controls;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Coral.Desktop.Services;

namespace Coral.Desktop.Theme;

/// <summary>
/// The covers lighting the app, published as dynamic resources so every window follows them:
/// <c>Now.*</c> from the playing track's cover (player bar, Now playing, mini player), and <c>Page.*</c> from the open
/// page's own cover (Album) or, for pages without one, the playing cover. Recomputed when the theme flips.
/// </summary>
public sealed class Lighting
{
    private readonly Application _app;
    private CoverColors _now = CoverColors.None;
    private CoverColors? _page;
    private Uri? _nowUrl, _pageUrl;
    private bool _pageOwn;

    public Lighting(Application app)
    {
        _app = app;
        app.ActualThemeVariantChanged += (_, _) => Apply();
        Apply();
    }

    public bool IsLight => _app.ActualThemeVariant == ThemeVariant.Light;

    /// <summary>The playing track's cover (null: nothing playing → coral).</summary>
    public async void SetNow(Uri? cover)
    {
        _nowUrl = cover;
        var c = await ImageStore.Shared.Colors(cover);
        if (_nowUrl != cover) return;
        _now = c;
        Apply();
    }

    /// <summary>The open page's cover; null makes the page follow the playing cover.</summary>
    public async void SetPage(Uri? cover)
    {
        _pageUrl = cover;
        _pageOwn = cover is not null;
        if (cover is null)
        {
            _page = null;
            Apply();
            return;
        }
        var c = await ImageStore.Shared.Colors(cover);
        if (_pageUrl != cover) return;
        _page = c;
        Apply();
    }

    private void Apply()
    {
        var light = IsLight;
        var r = _app.Resources;
        Publish(r, "Now", _now, light);
        Publish(r, "Page", _pageOwn && _page is { } p ? p : _now, light);
        Publish(r, "SignIn", CoverColors.None, light);
    }

    private static void Publish(IResourceDictionary r, string prefix, CoverColors c, bool light)
    {
        var fill = c.AccentFill(light);
        r[$"{prefix}.AccentFill"] = new SolidColorBrush(fill);
        r[$"{prefix}.AccentGlow"] = new SolidColorBrush(Color.FromArgb(light ? (byte)77 : (byte)89, fill.R, fill.G, fill.B));
        r[$"{prefix}.AccentText"] = new SolidColorBrush(c.AccentText(light));
        r[$"{prefix}.Secondary"] = new SolidColorBrush(c.SecondaryOnWash(light));
        var wash = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        };
        foreach (var stop in c.Wash(light)) wash.GradientStops.Add(stop);
        r[$"{prefix}.Wash"] = wash;
    }
}
