using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>Scrollable card rows ("Sonically similar") page through overflow cards with left/right arrows.</summary>
[Collection(nameof(Snapshots))]
public class CardRowScrollTests
{
    [AvaloniaFact]
    public async Task ArrowsPageThroughOverflowCards()
    {
        var prevMotion = Motion.Override;
        Motion.Override = true;
        try
        {
            var view = await ViewShell.Create(name: "card-scroll");
            view.Shell.ContentWidth = 600;
            Assert.Equal(3, view.Shell.CardColumns);
            var cards = Enumerable.Range(1, 6).Select(i => new CardViewModel($"Album {i}", "Artist", null, null, () => { })).ToList();
            var section = new CardSection("Sonically similar", cards) { Scrollable = true };
            var row = new CardRow { DataContext = section };
            var window = new Window { DataContext = view.Shell, Width = 700, Height = 400, Content = row };
            window.Show();
            window.UpdateLayout();
            try
            {
                var prev = row.FindControl<Button>("PrevButton")!;
                var next = row.FindControl<Button>("NextButton")!;
                var oneRow = row.GetVisualDescendants().OfType<OneRow>().Single();

                Assert.Equal("Scroll Sonically similar left", AutomationProperties.GetName(prev));
                Assert.Equal("Scroll Sonically similar right", AutomationProperties.GetName(next));
                Assert.True(prev.IsVisible && next.IsVisible);
                Assert.False(prev.IsEnabled);
                Assert.True(next.IsEnabled);
                Assert.Equal([true, true, true, false, false, false], oneRow.Children.Select(c => c.IsVisible));

                next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.Equal(3, row.Offset);
                Assert.True(prev.IsEnabled);
                Assert.False(next.IsEnabled);
                Assert.Equal([false, false, false, true, true, true], oneRow.Children.Select(c => c.IsVisible));

                prev.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.Equal(0, row.Offset);
                Assert.False(prev.IsEnabled);
                Assert.True(next.IsEnabled);
                Assert.Equal([true, true, true, false, false, false], oneRow.Children.Select(c => c.IsVisible));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Motion.Override = prevMotion;
        }
    }
}
