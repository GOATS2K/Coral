using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// A grid of cards, 24 apart and 32 between the rows (32 under the last row too), with as many columns as its width holds. It has tiles
/// only for the cards near the window, and new columns move the tiles that are there, so the page follows a dragged
/// sidebar with thousands of albums. All cards are equally high.
/// </summary>
public sealed class CardGrid : Panel
{
    private const double Gap = 24;
    private const double RowGap = 32;

    /// <summary>Tiles kept without a card, for the next ones: making a tile is the slow part.</summary>
    private const int MaxSpare = 40;

    public static readonly StyledProperty<IReadOnlyList<CardViewModel>?> CardsProperty =
        AvaloniaProperty.Register<CardGrid, IReadOnlyList<CardViewModel>?>(nameof(Cards));

    /// <summary>A run of cards: from the first one up to (not with) the end.</summary>
    private readonly record struct Run(int First, int End);

    /// <summary>The tiles by their card's place in the list. Children has the same order, for Tab.</summary>
    private readonly SortedList<int, CardTile> _tiles = [];
    private readonly Stack<CardTile> _spare = [];
    private INotifyCollectionChanged? _watched;
    private Rect _viewport;
    private Size _tile;
    /// <summary>The title and subtitle under the art, which is as high as it is wide. Read from the first tile.</summary>
    private double? _textHeight;
    private int _columns = 1;
    private Run _shown;

    static CardGrid() => AffectsMeasure<CardGrid>(CardsProperty);

    public CardGrid() => EffectiveViewportChanged += (_, e) =>
    {
        _viewport = e.EffectiveViewport;
        if (Near() != _shown) InvalidateMeasure();
    };

    /// <summary>A card came near the window and got a tile (by its place): a list that loads in pages loads it now.</summary>
    public event Action<int>? CardShown;

    /// <summary>The places of the cards that have a tile now.</summary>
    public IReadOnlyList<int> ShownCards => _tiles.Keys.ToList();

    public IReadOnlyList<CardViewModel>? Cards
    {
        get => GetValue(CardsProperty);
        set => SetValue(CardsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var cards = Cards ?? [];
        var width = availableSize.Width;
        _columns = ShellViewModel.Columns(width + ShellViewModel.PageMargins);
        var tileWidth = (width + Gap) / _columns - Gap;
        if (_textHeight is null && cards.Count > 0)
        {
            Show(cards, new Run(0, 1));
            _tiles.Values[0].Measure(new Size(tileWidth, double.PositiveInfinity));
            _textHeight = _tiles.Values[0].DesiredSize.Height - tileWidth;
        }
        _tile = new Size(tileWidth, tileWidth + (_textHeight ?? 0));
        _shown = Near();
        Show(cards, _shown);
        foreach (var tile in _tiles.Values) tile.Measure(new Size(_tile.Width, double.PositiveInfinity));
        return new Size(width, RowCount * (_tile.Height + RowGap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (at, tile) in _tiles)
            tile.Arrange(new Rect(new Point(at % _columns * (_tile.Width + Gap), at / _columns * (_tile.Height + RowGap)), _tile));
        return finalSize;
    }

    private int RowCount => ((Cards?.Count ?? 0) + _columns - 1) / _columns;

    /// <summary>The cards in the window, and one row above and below it.</summary>
    private Run Near()
    {
        var row = _tile.Height + RowGap;
        var first = Math.Clamp((int)Math.Floor(_viewport.Top / row) - 1, 0, RowCount);
        var end = Math.Clamp((int)Math.Ceiling(_viewport.Bottom / row) + 1, first, RowCount);
        return new Run(first * _columns, Math.Min(end * _columns, Cards?.Count ?? 0));
    }

    private void Show(IReadOnlyList<CardViewModel> cards, Run run)
    {
        foreach (var (at, tile) in _tiles.ToList())
        {
            if (at >= run.First && at < run.End) continue;
            // Scrolled away with the focus or an open menu: it stays, so the keys go on from it.
            if (at < cards.Count && (tile.IsKeyboardFocusWithin || tile.HasOpenMenu)) continue;
            _tiles.Remove(at);
            Children.Remove(tile);
            if (_spare.Count < MaxSpare) _spare.Push(tile);
        }
        for (var at = run.First; at < run.End; at++)
        {
            if (_tiles.ContainsKey(at)) continue;
            var tile = _spare.TryPop(out var spare) ? spare : new CardTile();
            tile.DataContext = cards[at];
            _tiles.Add(at, tile);
            Children.Insert(_tiles.IndexOfKey(at), tile);
            CardShown?.Invoke(at);
        }
        // The list changed: a tile takes the card that is in its place now.
        foreach (var (at, tile) in _tiles)
            if (tile.DataContext != cards[at]) tile.DataContext = cards[at];
    }

    // MARK: The list's changes, while the grid is on screen

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CardsProperty && VisualRoot is not null) Watch(Cards as INotifyCollectionChanged);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(Cards as INotifyCollectionChanged);
        InvalidateMeasure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    private void Watch(INotifyCollectionChanged? list)
    {
        if (_watched is not null) _watched.CollectionChanged -= ListChanged;
        _watched = list;
        if (_watched is not null) _watched.CollectionChanged += ListChanged;
    }

    private void ListChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateMeasure();
}
