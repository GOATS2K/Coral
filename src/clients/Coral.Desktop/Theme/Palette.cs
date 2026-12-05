using Avalonia.Media;

namespace Coral.Desktop.Theme;

/// <summary>The fixed tokens of docs/design/web/README.md "Tokens", one set per appearance.</summary>
public sealed record Palette(
    Color Ground,
    Color Text,
    Color Secondary,
    Color Brand,
    Color BrandNav,
    Color Hairline,
    Color Glass,
    Color Pill,
    Color Tile,
    Color ArtEdge,
    Color DotA,
    Color DotB,
    Color SidebarMac,
    Color SidebarWindows,
    Color SidebarSolid,
    Color OnAccent,
    Color Hover)
{
    public static readonly Palette Dark = new(
        Ground: Color.Parse("#0F1318"),
        Text: Color.Parse("#EEF2F6"),
        Secondary: Color.Parse("#9AA3AE"),
        Brand: Color.Parse("#FF6B5E"),
        BrandNav: Color.Parse("#FF8A7F"),
        Hairline: Color.FromArgb(20, 255, 255, 255),           // rgba(255,255,255,.08)
        Glass: Color.FromArgb(184, 22, 27, 34),                // rgba(22,27,34,.72)
        Pill: Color.FromArgb(33, 255, 255, 255),               // .13
        Tile: Color.FromArgb(20, 255, 255, 255),               // .08
        ArtEdge: Color.FromArgb(31, 255, 255, 255),            // white 12%
        DotA: Color.Parse("#46505C"),
        DotB: Color.Parse("#3A434E"),
        SidebarMac: Color.FromArgb(168, 22, 26, 32),           // rgba(22,26,32,.66)
        SidebarWindows: Color.FromArgb(204, 15, 19, 24),       // rgba(15,19,24,.80)
        SidebarSolid: Color.Parse("#14181D"),                  // rgba(255,255,255,.025) over the ground
        OnAccent: Color.Parse("#10141A"),
        Hover: Color.FromArgb(20, 255, 255, 255));

    public static readonly Palette Light = new(
        Ground: Color.Parse("#E3E9EF"),
        Text: Color.Parse("#111821"),
        Secondary: Color.Parse("#4F5A67"),
        Brand: Color.Parse("#7C403C"),
        BrandNav: Color.Parse("#7C403C"),
        Hairline: Color.FromArgb(26, 17, 24, 33),              // rgba(17,24,33,.10)
        Glass: Color.FromArgb(204, 236, 241, 246),             // rgba(236,241,246,.80)
        Pill: Color.FromArgb(18, 17, 24, 33),                  // .07
        Tile: Color.FromArgb(18, 17, 24, 33),
        ArtEdge: Color.FromArgb(26, 17, 24, 33),               // #111821 10%
        DotA: Color.Parse("#B9C3CD"),
        DotB: Color.Parse("#C6CED7"),
        SidebarMac: Color.FromArgb(153, 236, 240, 244),        // rgba(236,240,244,.60)
        SidebarWindows: Color.FromArgb(204, 227, 233, 239),    // rgba(227,233,239,.80)
        SidebarSolid: Color.Parse("#EAEFF4"),
        OnAccent: Colors.White,
        Hover: Color.FromArgb(15, 17, 24, 33));
}
