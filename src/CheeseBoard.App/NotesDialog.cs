using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>A list of things to know, with OK.</summary>
internal sealed class NotesDialog : Window
{
    public NotesDialog(string title, IReadOnlyList<string> notes)
    {
        Title = CheeseApp.Name;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => Close();
        var list = new StackPanel { Spacing = 8 };
        foreach (var note in notes) list.Children.Add(new SelectableTextBlock { Text = "•  " + note, FontSize = 12, TextWrapping = TextWrapping.Wrap });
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

    public static Task ShowAsync(Window owner, string title, IReadOnlyList<string> notes) => new NotesDialog(title, notes).ShowDialog(owner);
}
