using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseBoard.App.Scripts;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>A list of things to know, with OK.</summary>
internal sealed class NotesDialog : Window
{
    /// <param name="title">The heading.</param>
    /// <param name="notes">The lines.</param>
    /// <param name="isOutput">What a script printed: one text with even letters, to copy.</param>
    public NotesDialog(string title, IReadOnlyList<string> notes, bool isOutput = false)
    {
        Title = CheeseApp.Name;
        Width = isOutput ? 720 : 520;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => Close();
        var list = new StackPanel { Spacing = 8 };
        if (isOutput) list.Children.Add(new SelectableTextBlock { Text = string.Join("\n", notes), FontSize = 12, FontFamily = Fonts.Monospace, TextWrapping = TextWrapping.Wrap });
        else foreach (var note in notes) list.Children.Add(new SelectableTextBlock { Text = "•  " + note, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        Content = new StackPanel
        {
            Margin = new(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = title, Classes = { "heading" }, TextWrapping = TextWrapping.Wrap },
                new ScrollViewer { MaxHeight = 380, Content = list },
                ok,
            },
        };
    }

    public static Task ShowAsync(Window owner, string title, IReadOnlyList<string> notes, bool isOutput = false) => new NotesDialog(title, notes, isOutput).ShowDialog(owner);
}
