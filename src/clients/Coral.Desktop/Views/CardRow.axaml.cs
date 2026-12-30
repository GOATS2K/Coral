using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class CardRow : UserControl
{
    public static readonly StyledProperty<int> OffsetProperty = AvaloniaProperty.Register<CardRow, int>(nameof(Offset), 0);

    public int Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    private readonly Button? _prev, _next;
    private ShellViewModel? _shell;

    public CardRow()
    {
        AvaloniaXamlLoader.Load(this);
        _prev = this.FindControl<Button>("PrevButton");
        _next = this.FindControl<Button>("NextButton");
        if (_prev is not null) _prev.Click += (_, _) => Step(-1);
        if (_next is not null) _next.Click += (_, _) => Step(1);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch((VisualRoot as Window)?.DataContext as ShellViewModel);
        Sync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Offset = 0;
        Sync();
    }

    private void Watch(ShellViewModel? shell)
    {
        if (_shell is not null) _shell.PropertyChanged -= ShellChanged;
        _shell = shell;
        if (_shell is not null) _shell.PropertyChanged += ShellChanged;
    }

    private void ShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CardColumns)) Sync();
    }

    private void Step(int dir)
    {
        if (DataContext is not CardSection section) return;
        var cols = Math.Max(1, _shell?.CardColumns ?? 1);
        var max = Math.Max(0, section.Cards.Count - cols);
        Offset = Math.Clamp(Offset + dir * cols, 0, max);
        Sync();
    }

    private void Sync()
    {
        var section = DataContext as CardSection;
        var cols = Math.Max(1, _shell?.CardColumns ?? 1);
        var count = section?.Cards.Count ?? 0;
        var max = Math.Max(0, count - cols);
        if (Offset > max) Offset = max;
        var show = section?.Scrollable == true && count > cols;
        var title = section?.Title ?? "";
        if (_prev is not null)
        {
            var label = $"Scroll {title} left";
            _prev.IsVisible = show;
            _prev.IsEnabled = Offset > 0;
            AutomationProperties.SetName(_prev, label);
            ToolTip.SetTip(_prev, label);
        }
        if (_next is not null)
        {
            var label = $"Scroll {title} right";
            _next.IsVisible = show;
            _next.IsEnabled = Offset < max;
            AutomationProperties.SetName(_next, label);
            ToolTip.SetTip(_next, label);
        }
    }
}
