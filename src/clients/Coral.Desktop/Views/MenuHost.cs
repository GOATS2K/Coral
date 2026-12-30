using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Layout;
using Avalonia.Media;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Views;

/// <summary>A section label in a menu. A Separator, so the menu doesn't wrap it in a MenuItem or focus it.</summary>
public sealed class MenuHeader : Separator;

/// <summary>
/// Menus, drawn by the app (a styled ContextMenu, not the native one) so they look the same on macOS and Windows:
/// 248px, r12, padding 6; 36px items with an 18px icon and 15px text; submenus beside their item. ··· anchors under
/// the button with right edges aligned; right-click opens at the pointer. Popups are overlays, so the menu flips to
/// stay inside the window.
/// </summary>
public static class MenuHost
{
    /// <summary>The control whose menu is open (cards get a 2px ring while it is, rows stay lit).</summary>
    private static Control? _owner;

    /// <summary>A menu is open (quick search's keys leave it alone).</summary>
    public static bool IsOpen => _owner is not null;

    /// <summary>Room around a menu panel for its shadow; Styles.axaml's menu templates use the same margin.</summary>
    public static readonly Thickness ShadowRoom = new(24, 8, 24, 40);

    /// <param name="owner">The control that shows "menuOpen" while the menu is open (default: the anchor).</param>
    /// <param name="above">Open above the anchor instead: X is the panel's inset from the anchor's left edge, Y the gap
    /// between the panel and the anchor's top (the player bar menu).</param>
    /// <param name="underStart">Hang from the anchor's bottom-left (a row opened by the Menu key or Shift+F10) instead
    /// of its bottom-right (a ··· button).</param>
    public static ContextMenu Show(Control anchor, IReadOnlyList<MenuEntry> entries, bool atPointer, double? width = null, Control? owner = null,
        bool underStart = false, Vector? above = null)
    {
        owner ??= anchor;
        // A menu with a long item (Don’t recommend this track) is 272px; the rest are 248.
        var w = width ?? (entries.Any(e => e.Wide) ? 272 : 248);
        // A row's ··· only shows on hover; opened any other way, the menu hangs from the row instead.
        if (!anchor.IsEffectivelyVisible || anchor.Bounds.Width <= 0) anchor = owner;
        // The menu takes the zoom from its anchor (Popup.InheritsTransform); its offsets are in the window's pixels.
        var z = Zoom.Shared.Value;
        var room = ShadowRoom * z;
        var menu = new ContextMenu
        {
            // The panel sits inside a transparent margin (ShadowRoom) so the popup doesn't clip its shadow.
            Width = w + ShadowRoom.Left + ShadowRoom.Right,
            Placement = atPointer ? PlacementMode.Pointer : underStart ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.BottomEdgeAlignedRight,
            PlacementTarget = anchor,
            HorizontalOffset = atPointer || underStart ? -room.Left : room.Right,
            // 4 under the button, as every menu opened from a button.
            VerticalOffset = atPointer ? -room.Top : 4 * z - room.Top,
            ItemsSource = entries.Select(Item).ToList(),
        };
        if (above is { } a)
        {
            menu.Placement = PlacementMode.TopEdgeAlignedLeft;
            menu.HorizontalOffset = (a.X - ShadowRoom.Left) * z;
            menu.VerticalOffset = (ShadowRoom.Bottom - a.Y) * z;
            // The shadow room pokes past the window's left edge; flipping or sliding would move the panel off its spot.
            menu.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.FlipY | PopupPositionerConstraintAdjustment.SlideY
                | PopupPositionerConstraintAdjustment.ResizeY;
        }
        menu.Classes.Add("coral");
        _owner?.Classes.Remove("menuOpen");
        _owner = owner;
        owner.Classes.Add("menuOpen");
        menu.Closed += (_, _) =>
        {
            owner.Classes.Remove("menuOpen");
            if (_owner == owner) _owner = null;
        };
        menu.Open(anchor);
        return menu;
    }

    private static Control Item(MenuEntry e)
    {
        if (e.IsSeparator) return new Separator();
        if (e.IsHeader) return new MenuHeader { Tag = e.Label };
        var item = new MenuItem
        {
            Header = e.Detail is { } detail ? WithDetail(e.Label, detail) : e.Label,
            Icon = e switch
            {
                { Mosaic: { } mosaic } => new Cover { Sources = mosaic, Width = 24, Height = 24, Radius = 4 },
                { Checked: true } => new Icon { Data = Theme.Icons.Check, Size = 18 },
                { Checked: false } => new Panel(),
                { Icon: { } icon } => new Icon { Data = icon, Size = 18, Filled = e.Filled },
                _ => null,
            },
            IsEnabled = e.Pick is not null || e.Children is { Count: > 0 },
        };
        if (e.Mosaic is not null) item.Classes.Add("mosaic");
        if (e.Destructive) item.Classes.Add("destructive");
        if (e.Greyed) item.Classes.Add("greyed");
        if (e.Children is { } children) item.ItemsSource = children.Select(Item).ToList();
        else if (e.Pick is { } pick) item.Click += (_, _) => pick();
        return item;
    }

    /// <summary>The label keeps its width; the detail takes what's left, right-aligned, and trims.</summary>
    private static Control WithDetail(string label, string detail)
    {
        var row = new DockPanel();
        var text = new TextBlock { Text = label };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        row.Children.Add(new TextBlock
        {
            Text = detail, Classes = { "menuDetail" }, Margin = new Thickness(12, 0, 0, 0),
            TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }
}
