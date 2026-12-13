using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App.Schematic;

/// <summary>The schematic's colours, resolved from the suite theme (never hard-coded), for one theme variant.</summary>
internal sealed record Palette(IBrush Background, IBrush Grid, IBrush Line, IBrush Body, IBrush Wire, IBrush Text, IBrush Muted, IBrush Selection, IBrush SelectionFill, IBrush Unconnected, IBrush Label, IBrush Ghost, IBrush Error, IBrush Warning, IBrush Info, IBrush Positive)
{
    public static Palette Resolve(Control control)
    {
        var variant = control.ActualThemeVariant;
        IBrush Get(string key) => control.TryFindResource(key, variant, out var value) && value is IBrush brush ? brush : Brushes.Gray;
        return new(
            Get(ThemeKeys.Background), Get(ThemeKeys.BorderStrong), Get(ThemeKeys.Text), Get(ThemeKeys.Raised), Get(ThemeKeys.Accent),
            Get(ThemeKeys.Text), Get(ThemeKeys.TextMuted), Get(ThemeKeys.AccentStrong), Get(ThemeKeys.AccentSoft), Get(ThemeKeys.Danger),
            Get(ThemeKeys.Series(2)), Get(ThemeKeys.TextFaint), Get(ThemeKeys.Danger), Get(ThemeKeys.Warning), Get(ThemeKeys.TextMuted), Get(ThemeKeys.Success));
    }

    /// <summary>The fallback for a control outside a themed tree (tests, previews before attachment).</summary>
    public static bool IsDark(Control control) => control.ActualThemeVariant == ThemeVariant.Dark;
}
