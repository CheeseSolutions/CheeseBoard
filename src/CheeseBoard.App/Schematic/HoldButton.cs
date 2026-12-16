using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace CheeseBoard.App.Schematic;

/// <summary>A button that says whether it is being held down, for a push button of the running simulation.</summary>
public sealed class HoldButton : Button
{
    public static readonly StyledProperty<bool> IsHeldProperty = AvaloniaProperty.Register<HoldButton, bool>(nameof(IsHeld), defaultBindingMode: BindingMode.TwoWay);

    public bool IsHeld
    {
        get => GetValue(IsHeldProperty);
        set => SetValue(IsHeldProperty, value);
    }

    // It looks like the theme's button.
    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPressedProperty) SetCurrentValue(IsHeldProperty, IsPressed);
    }
}
