using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views;

/// <summary>The chip that follows the pointer outside Coral's window while dragged files come from the server.</summary>
public partial class DragFetchWindow : Window
{
    public DragFetchWindow() => InitializeComponent();

    /// <summary>12 right of and below the pointer, as the chip in the window. The window has 24 and 8 more, for the shadow.</summary>
    public static readonly Point FromPointer = new(12 - 24, 12 - 8);
}
