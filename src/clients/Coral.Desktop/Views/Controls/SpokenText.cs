using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A text that screen readers say in other words: "14 September 2021" for "14 Sept 2021". A plain TextBlock always
/// gives them its text, also with <c>AutomationProperties.Name</c> set.
/// </summary>
public sealed class SpokenText : TextBlock
{
    public static readonly StyledProperty<string?> SpokenProperty = AvaloniaProperty.Register<SpokenText, string?>(nameof(Spoken));

    public string? Spoken { get => GetValue(SpokenProperty); set => SetValue(SpokenProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SpokenProperty)
            ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, change.OldValue, change.NewValue);
    }

    private sealed class Peer(SpokenText text) : TextBlockAutomationPeer(text)
    {
        protected override string? GetNameCore() => text.Spoken ?? base.GetNameCore();
    }
}
