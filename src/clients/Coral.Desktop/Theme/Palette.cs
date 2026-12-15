using Avalonia.Media;

namespace Coral.Desktop.Theme;

/// <summary>
/// The ground colour per appearance, for code that builds brushes (the wash's last stop). Every other colour token is a
/// brush in App.axaml's theme dictionaries.
/// </summary>
public sealed record Palette(Color Ground)
{
    public static readonly Palette Dark = new(Ground: Color.Parse("#0F1318"));

    public static readonly Palette Light = new(Ground: Color.Parse("#E3E9EF"));
}
