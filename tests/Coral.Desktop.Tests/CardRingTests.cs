using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>Web design review (2026-12-05): a card's focus ring stays while a menu opened from the keyboard is up, never for one opened with the pointer.</summary>
[Collection(nameof(Snapshots))]
public class CardRingTests
{
    private sealed record Setup(Window Window, Button Card, Border Ring);

    private static Setup Show()
    {
        var tile = new CardTile { DataContext = new CardViewModel("Title", "Artist", null, null, () => { }), Width = 169 };
        var window = new Window { Width = 220, Height = 300, Content = tile };
        window.Show();
        var card = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("card"));
        var ring = card.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("ring"));
        card.Focus(NavigationMethod.Tab);
        window.UpdateLayout();
        return new Setup(window, card, ring);
    }

    [AvaloniaFact]
    public void AMenuOpenedFromTheKeyboardKeepsTheRing()
    {
        var (window, card, ring) = Show();
        window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
        card.Classes.Add("menuOpen");
        window.UpdateLayout();
        Assert.True(ring.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void AMenuOpenedWithThePointerHidesTheRing()
    {
        var (window, card, ring) = Show();
        Assert.True(ring.IsEffectivelyVisible);
        var centre = card.TranslatePoint(new Point(60, 60), window)!.Value;
        window.MouseDown(centre, MouseButton.Right);
        card.Classes.Add("menuOpen");
        window.UpdateLayout();
        Assert.False(ring.IsEffectivelyVisible);
    }
}
