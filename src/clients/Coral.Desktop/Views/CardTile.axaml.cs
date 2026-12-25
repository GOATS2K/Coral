using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// A card. Album and playlist cards also have the hover play circle, in the cover's dominant colour, and ···.
/// While playback started from this release, the card has class "here" (the circle stays) and "playing" (it shows
/// pause); the circle then pauses and resumes instead of starting over.
/// </summary>
public partial class CardTile : UserControl
{
    private readonly Button _card;
    private readonly Border _circle;
    private Player? _player;
    private bool _byKeyboard;

    public CardTile()
    {
        AvaloniaXamlLoader.Load(this);
        _card = (Button)Content!;
        _circle = this.FindControl<Border>("PlayCircle")!;
        _circle.Tag = Brushes.White;
        this.FindControl<Button>("PlayButton")!.Click += Play;
        // The art's focus ring shows for keyboard focus, and stays while a menu opened
        // from the keyboard is up; a menu opened with the pointer never shows it.
        // How the menu was opened is the last input inside the card: a key (Enter on ···, the menu key, Shift+F10)
        // or the pointer (click on ···, right-click). Focus arriving by Tab is neither, so it counts as the pointer.
        _card.AddHandler(KeyDownEvent, (_, _) => _byKeyboard = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        _card.AddHandler(PointerPressedEvent, (_, _) => _byKeyboard = false, RoutingStrategies.Tunnel, handledEventsToo: true);
        _card.Classes.CollectionChanged += (_, _) =>
        {
            var open = _card.Classes.Contains("menuOpen");
            if (open && _byKeyboard && _card.Classes.Contains(":focus-visible") && !_card.Classes.Contains("kbdRing")) _card.Classes.Add("kbdRing");
            else if (!open && _card.Classes.Contains("kbdRing")) _card.Classes.Remove("kbdRing");
        };
    }

    /// <summary>Its ··· or right-click menu is open.</summary>
    public bool HasOpenMenu => _card.Classes.Contains("menuOpen");

    private ShellViewModel? Shell => TopLevel.GetTopLevel(this)?.DataContext as ShellViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _player = Shell?.Player;
        if (_player is not null) _player.PropertyChanged += PlayerChanged;
        UpdateHere();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_player is not null) _player.PropertyChanged -= PlayerChanged;
        _player = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UpdateHere();
        if (DataContext is not CardViewModel { HasHoverActions: true } card) return;
        TakeColours(card).Forget();
    }

    private async Task TakeColours(CardViewModel card)
    {
        _circle.Background = new SolidColorBrush(Color.Parse("#5A5F66"));
        _circle.Tag = Brushes.White;
        var colours = await ImageStore.Shared.Dominant(card.ColourSources);
        if (DataContext != card || colours is null) return;
        _circle.Background = new SolidColorBrush(colours.Fill);
        _circle.Tag = new SolidColorBrush(colours.Glyph);
    }

    private void PlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.Context) or nameof(Player.Paused) or nameof(Player.Current)) UpdateHere();
    }

    private void UpdateHere()
    {
        var here = DataContext is CardViewModel card && Shell is { } shell && shell.Player.Current is not null && shell.IsPlayingFrom(card.Target);
        _card.Classes.Set("here", here);
        _card.Classes.Set("playing", here && _player is { Paused: false });
    }

    private void Play(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not CardViewModel { Target: { } target } || Shell is not { } shell) return;
        if (_card.Classes.Contains("here")) shell.Player.Toggle();
        else
        {
            // Offline with nothing downloaded it only says so: nothing was played.
            if (Coral.Desktop.Services.DownloadStore.Current?.Missing(target) != true) ((CardViewModel)DataContext).Opened?.Invoke();
            shell.PlayFromStart(target).Forget();
        }
    }
}
