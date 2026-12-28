using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// A release and its tracks on the artist page. Its line is one wrapping text: "with ", each other artist as a link,
/// then " · 2015 · 26 tracks · 2 h 12 min", so a long line wraps where the words are. <see cref="ReleaseSlot"/> draws it
/// near the window and loads its tracks. A long release's rows come a few at a time, so scrolling goes on between them.
/// </summary>
public partial class ReleaseTracksView : UserControl
{
    private const int RowsAtOnce = 3;

    private readonly ItemsControl _tracks;
    private readonly ObservableCollection<TrackRowViewModel> _shown = [];
    private ReleaseTracksViewModel? _release;
    private bool _adding;

    public ReleaseTracksView()
    {
        AvaloniaXamlLoader.Load(this);
        _tracks = this.FindControl<ItemsControl>("Tracks")!;
        _tracks.ItemsSource = _shown;
    }

    /// <summary>Starts the rows again. The list has their full height from the start, so nothing below moves.</summary>
    private void FillTracks()
    {
        _shown.Clear();
        _tracks.MinHeight = _release?.TracksHeightNow ?? 0;
        AddTracks();
    }

    private void AddTracks()
    {
        if (_adding || _release is not { } release) return;
        foreach (var row in release.Rows.Skip(_shown.Count).Take(RowsAtOnce).ToList()) _shown.Add(row);
        if (_shown.Count == release.Rows.Count)
        {
            if (_shown.Count > 0) _tracks.MinHeight = 0;
            return;
        }
        _adding = true;
        Dispatcher.UIThread.Post(() =>
        {
            _adding = false;
            AddTracks();
        }, DispatcherPriority.Background);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_release is not null) _release.PropertyChanged -= OnChanged;
        _release = DataContext as ReleaseTracksViewModel;
        if (_release is not null) _release.PropertyChanged += OnChanged;
        FillLine();
        FillTracks();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReleaseTracksViewModel.LineRest)) FillLine();
        else if (e.PropertyName == nameof(ReleaseTracksViewModel.Rows)) FillTracks();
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
                    var button = new LineLink { Content = name, Command = link.OpenCommand, Classes = { "plain", "lineLink" }, Padding = new Avalonia.Thickness(0) };
                    Avalonia.Automation.AutomationProperties.SetName(button, link.Name);
                    inlines.Add(new InlineUIContainer(button) { BaselineAlignment = Avalonia.Media.BaselineAlignment.Baseline });
                }
                inlines.Add(new Run(r.LineRest));
            }
            text.Inlines = inlines;
        }
    }

    /// <summary>An artist's name in the line. It tells the line where its text's baseline is, so both sit at one height.</summary>
    private sealed class LineLink : Button
    {
        // Drawn and styled as a Button
        protected override Type StyleKeyOverride => typeof(Button);

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = base.MeasureOverride(availableSize);
            if (Content is TextBlock name) TextBlock.SetBaselineOffset(this, name.TextLayout.Baseline);
            return size;
        }
    }
}
