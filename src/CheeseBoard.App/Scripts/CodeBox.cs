using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Rendering;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App.Scripts;

/// <summary>A text editor for C# in the theme's colours (as in CheeseCAD).</summary>
internal sealed class CodeBox : TextEditor
{
    private static IHighlightingDefinition? _highlighting;

    public CodeBox(string code)
    {
        Text = code;
        ShowLineNumbers = true;
        FontFamily = Fonts.Monospace;
        FontSize = 13;
        SyntaxHighlighting = Highlighting();
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Background));
        Bind(ForegroundProperty, this.GetResourceObservable(ThemeKeys.SyntaxPlain));
        Bind(LineNumbersForegroundProperty, this.GetResourceObservable(ThemeKeys.TextFaint));
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 4;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
    }

    protected override Type StyleKeyOverride => typeof(TextEditor);

    /// <summary>A colour of the theme now.</summary>
    public static IBrush Brush(string key) =>
        Application.Current is { } app && app.TryGetResource(key, app.ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;

    private static IHighlightingDefinition? Highlighting()
    {
        if (_highlighting is not null || HighlightingManager.Instance.GetDefinition("C#") is not { } definition) return _highlighting;
        foreach (var color in definition.NamedHighlightingColors)
        {
            var name = color.Name ?? "";
            var key = name switch
            {
                _ when name.Contains("Comment", StringComparison.Ordinal) => ThemeKeys.SyntaxComment,
                _ when name.Contains("String", StringComparison.Ordinal) || name == "Char" => ThemeKeys.SyntaxString,
                _ when name.Contains("Number", StringComparison.Ordinal) => ThemeKeys.SyntaxNumber,
                "MethodCall" => ThemeKeys.SyntaxFunction,
                "Preprocessor" => ThemeKeys.SyntaxMeta,
                "Punctuation" => ThemeKeys.SyntaxPunctuation,
                _ when name.Contains("Keyword", StringComparison.Ordinal) || name is "Modifiers" or "Visibility" or "TrueFalse" or "GetSetAddRemove" or "ParameterModifiers" => ThemeKeys.SyntaxKeyword,
                _ => ThemeKeys.SyntaxType,
            };
            color.Foreground = new ThemeBrush(key);
            color.Background = null;
        }
        return _highlighting = definition;
    }

    // Read when drawn, so a theme switch recolours the code.
    private sealed class ThemeBrush(string key) : HighlightingBrush
    {
        public override IBrush GetBrush(ITextRunConstructionContext context) => Brush(key);

        public override string ToString() => key;
    }
}
