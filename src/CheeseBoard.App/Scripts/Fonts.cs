using Avalonia.Media;

namespace CheeseBoard.App.Scripts;

/// <summary>The font of code and of what scripts print.</summary>
internal static class Fonts
{
    private static readonly string[] Preferred =
        ["JetBrains Mono", "Fira Code", "Cascadia Mono", "Source Code Pro", "Hack", "DejaVu Sans Mono", "Adwaita Mono", "Liberation Mono", "Noto Sans Mono", "Consolas", "Menlo"];

    /// <summary>The first installed of the usual programming fonts.</summary>
    public static FontFamily Monospace => field ??= Find();

    private static FontFamily Find()
    {
        var installed = FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(Preferred.FirstOrDefault(installed.Contains) ?? "monospace");
    }
}
