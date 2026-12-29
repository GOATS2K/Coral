using Avalonia.Controls;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Services;

namespace Coral.Desktop.Theme;

/// <summary>
/// The covers lighting the app, published as dynamic resources so every window follows them:
/// <c>Now.*</c> from the playing track's cover (player bar, Now playing, mini player), and <c>Page.*</c> from the open
/// page's own cover (Album) or, for pages without one, the playing cover. Recomputed when the theme flips.
/// A track change moves the colours over 400 ms ease-in-out by tweening the published brushes in place;
/// theme flips, page changes and reduced motion swap them at once.
/// </summary>
public sealed class Lighting
{
    private readonly Application _app;
    private CoverColors _now = CoverColors.None;
    private CoverColors? _page;
    private Uri? _nowUrl, _pageUrl;
    private bool _pageOwn;
    private bool _pageWash = true;
    private readonly Dictionary<string, CoverBrushes> _brushes = [];
    private DispatcherTimer? _tween;

    /// <summary>The brushes published under one prefix; a tween changes their colours, so bindings stay put.</summary>
    private sealed record CoverBrushes(SolidColorBrush Fill, SolidColorBrush Text, SolidColorBrush Playing,
        SolidColorBrush Secondary, LinearGradientBrush Wash, LinearGradientBrush EvenWash);

    /// <summary>The colours behind one prefix's brushes.</summary>
    private sealed record CoverPalette(Color Fill, Color Text, Color Playing, Color Secondary, IReadOnlyList<Color> Wash,
        IReadOnlyList<Color> EvenWash)
    {
        public static CoverPalette Of(CoverBrushes b) => new(b.Fill.Color, b.Text.Color, b.Playing.Color, b.Secondary.Color,
            b.Wash.GradientStops.Select(s => s.Color).ToList(), b.EvenWash.GradientStops.Select(s => s.Color).ToList());
    }

    /// <summary>Where the even Wash's stops sit (the web's artist page): the top colour, then 78%, 48% and 20% of it.</summary>
    private static readonly double[] EvenOffsets = [0, 0.22, 0.46, 0.72, 1];

    /// <summary>What one prefix should show, and whether to move there (a track change) or swap.</summary>
    private sealed record Target(string Prefix, CoverColors Colours, bool Animate);

    /// <summary>One prefix's brushes moving between two palettes.</summary>
    private sealed record Move(CoverBrushes Brushes, CoverPalette From, CoverPalette To);

    public Lighting(Application app)
    {
        _app = app;
        app.ActualThemeVariantChanged += (_, _) => Apply();
        Apply();
    }

    public bool IsLight => _app.ActualThemeVariant == ThemeVariant.Light;

    /// <summary>The playing track's cover (null: nothing playing → coral).</summary>
    public void SetNow(Uri? cover) => ShowNow(cover).Forget();

    private async Task ShowNow(Uri? cover)
    {
        _nowUrl = cover;
        var c = await ImageStore.Shared.Colors(cover);
        if (_nowUrl != cover) return;
        _now = c;
        Apply(animateNow: true);
    }

    /// <summary>The open page's cover; null makes the page follow the playing cover.</summary>
    /// <param name="wash">Without a Wash the page's secondary text stays grey.</param>
    public void SetPage(Uri? cover, bool wash)
    {
        _pageWash = wash;
        ShowPage(cover).Forget();
    }

    private async Task ShowPage(Uri? cover)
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

    private void Apply(bool animateNow = false)
    {
        var light = IsLight;
        var pageFollowsNow = !(_pageOwn && _page is not null);
        Target[] targets =
        [
            new("Now", _now, animateNow),
            new("Page", pageFollowsNow ? _now : _page.GetValueOrDefault(), animateNow && pageFollowsNow),
            new("SignIn", CoverColors.None, false),
        ];
        _tween?.Stop();
        _tween = null;
        var moves = new List<Move>();
        foreach (var target in targets)
        {
            var to = PaletteOf(target.Colours, light);
            if (target.Prefix == "Page" && !_pageWash) to = to with { Secondary = Grey() };
            // Shadows can't be tweened in place: a track change swaps it.
            _app.Resources[$"{target.Prefix}.AccentGlow"] = Glow(target.Colours, light);
            if (target.Animate && !Motion.Reduced && _brushes.TryGetValue(target.Prefix, out var b) && b.Wash.GradientStops.Count == to.Wash.Count)
                moves.Add(new Move(b, CoverPalette.Of(b), to));
            else
                Publish(target.Prefix, to, light);
        }
        if (moves.Count > 0) Tween(moves);
    }

    /// <summary>The theme's own secondary colour.</summary>
    private Color Grey() => _app.TryGetResource("Secondary", _app.ActualThemeVariant, out var r) && r is ISolidColorBrush b ? b.Color : Colors.Gray;

    /// <summary>The glow under accent pills: 0 6px 18px hsla(h, 60%, 50%, .3), light .18.</summary>
    private static BoxShadows Glow(CoverColors c, bool light) =>
        new(new BoxShadow { OffsetY = 6, Blur = 18, Color = CoverColors.Hsl(c.Hue, 0.6, 0.5, light ? (byte)46 : (byte)77) });

    private static CoverPalette PaletteOf(CoverColors c, bool light)
    {
        var fill = c.AccentFill(light);
        var wash = c.Wash(light);
        return new CoverPalette(fill, c.AccentText(light),
            c.PlayingText(light), c.SecondaryOnWash(light), wash.Select(s => s.Color).ToList(), Even(wash, light));
    }

    /// <summary>
    /// The even Wash: dark, the top colour mixed into the ground at 100%, 78%, 48%, 20% and 0%, so no step shows on a
    /// tall page. Light keeps the usual Wash, sampled at the same five places.
    /// </summary>
    private static List<Color> Even(IReadOnlyList<GradientStop> wash, bool light)
    {
        var ground = wash[^1].Color;
        if (!light) return [.. new[] { 1, 0.78, 0.48, 0.20, 0 }.Select(k => Mix(ground, wash[0].Color, k))];
        Color At(double x)
        {
            var i = 1;
            while (i < wash.Count - 1 && wash[i].Offset < x) i++;
            var (a, b) = (wash[i - 1], wash[i]);
            return Mix(a.Color, b.Color, (x - a.Offset) / (b.Offset - a.Offset));
        }
        return [.. EvenOffsets.Select(At)];
    }

    private void Publish(string prefix, CoverPalette p, bool light)
    {
        var wash = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        };
        var offsets = CoverColors.None.Wash(light).Select(s => s.Offset).ToList();
        for (var i = 0; i < p.Wash.Count; i++) wash.GradientStops.Add(new GradientStop(p.Wash[i], offsets[i]));
        var even = new LinearGradientBrush { StartPoint = wash.StartPoint, EndPoint = wash.EndPoint };
        for (var i = 0; i < p.EvenWash.Count; i++) even.GradientStops.Add(new GradientStop(p.EvenWash[i], EvenOffsets[i]));
        var b = new CoverBrushes(new SolidColorBrush(p.Fill), new SolidColorBrush(p.Text),
            new SolidColorBrush(p.Playing), new SolidColorBrush(p.Secondary), wash, even);
        _brushes[prefix] = b;
        var r = _app.Resources;
        r[$"{prefix}.AccentFill"] = b.Fill;
        r[$"{prefix}.AccentText"] = b.Text;
        r[$"{prefix}.PlayingText"] = b.Playing;
        r[$"{prefix}.Secondary"] = b.Secondary;
        r[$"{prefix}.Wash"] = wash;
        r[$"{prefix}.EvenWash"] = even;
    }

    private void Tween(List<Move> moves)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => { });
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, clock.Elapsed / Motion.Colours);
            var e = Motion.EaseInOut.Ease(t);
            foreach (var (b, from, to) in moves)
            {
                b.Fill.Color = Mix(from.Fill, to.Fill, e);
                b.Text.Color = Mix(from.Text, to.Text, e);
                b.Playing.Color = Mix(from.Playing, to.Playing, e);
                b.Secondary.Color = Mix(from.Secondary, to.Secondary, e);
                for (var i = 0; i < to.Wash.Count; i++) b.Wash.GradientStops[i].Color = Mix(from.Wash[i], to.Wash[i], e);
                for (var i = 0; i < to.EvenWash.Count; i++) b.EvenWash.GradientStops[i].Color = Mix(from.EvenWash[i], to.EvenWash[i], e);
            }
            if (t >= 1) timer.Stop();
        };
        _tween = timer;
        timer.Start();
    }

    private static Color Mix(Color a, Color b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromArgb(M(a.A, b.A), M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }
}
