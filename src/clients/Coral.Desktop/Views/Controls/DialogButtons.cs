using Avalonia.Controls;
using Avalonia.Layout;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A dialog's button row: right-aligned, gap 12, written Cancel first and the primary last. That's the order on macOS
/// and Linux; on Windows the primary comes first, as Windows dialogs put OK before Cancel.
/// </summary>
public class DialogButtons : StackPanel
{
    /// <summary>Windows puts the primary button first.</summary>
    public static bool PrimaryFirst => Chrome.Windows;

    public DialogButtons()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 12;
        HorizontalAlignment = HorizontalAlignment.Right;
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (!PrimaryFirst) return;
        var buttons = Children.ToList();
        buttons.Reverse();
        Children.Clear();
        Children.AddRange(buttons);
    }
}
