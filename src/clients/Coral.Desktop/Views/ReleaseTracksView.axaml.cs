using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// A release and its tracks on the artist page. Its line is one wrapping text: "with ", each other artist as a link,
/// then " · 2015 · 26 tracks · 2 h 12 min", so a long line wraps where the words are. The list builds a block only near
/// the window, and a built block loads its tracks.
/// </summary>
public partial class ReleaseTracksView : UserControl
{
    private ReleaseTracksViewModel? _release;

    public ReleaseTracksView() => AvaloniaXamlLoader.Load(this);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_release is not null) _release.PropertyChanged -= OnChanged;
        _release = DataContext as ReleaseTracksViewModel;
        if (_release is not null) _release.PropertyChanged += OnChanged;
        FillLine();
        Load();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    private void Load()
    {
        if (_release is not null && this.FindAncestorOfType<ArtistView>()?.DataContext is ArtistPageViewModel page) _ = page.LoadBlock(_release);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReleaseTracksViewModel.LineRest)) FillLine();
    }

    private void FillLine()
    {
        foreach (var text in this.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("line")))
        {
            var inlines = new InlineCollection();
            if (_release is { } r)
            {
                if (r.HasLinesBefore) inlines.Add(new Run(r.LinesBefore));
                foreach (var link in r.Links)
                {
                    if (link.HasBefore) inlines.Add(new Run(link.Before));
                    var name = new TextBlock { Text = link.Name, Classes = { "t13" } };
                    var button = new Button { Content = name, Command = link.OpenCommand, Classes = { "plain", "lineLink" }, Padding = new Avalonia.Thickness(0) };
                    Avalonia.Automation.AutomationProperties.SetName(button, link.Name);
                    inlines.Add(new InlineUIContainer(button) { BaselineAlignment = Avalonia.Media.BaselineAlignment.TextBottom });
                }
                inlines.Add(new Run(r.LineRest));
            }
            text.Inlines = inlines;
        }
    }
}
