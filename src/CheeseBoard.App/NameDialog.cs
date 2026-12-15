using Avalonia.Controls;
using Avalonia.Layout;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>Asks for a name: a text box, the action's button and Cancel.</summary>
internal sealed class NameDialog : Window
{
    public NameDialog(string question, string hint, string suggestion, string action)
    {
        Title = CheeseApp.Name;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var name = new TextBox { Text = suggestion, PlaceholderText = hint, MaxLength = 80 };
        var ok = new Button { Content = action, Classes = { "accent" }, IsDefault = true, IsEnabled = !string.IsNullOrWhiteSpace(suggestion) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        name.TextChanged += (_, _) => ok.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        ok.Click += (_, _) => Close(name.Text);
        cancel.Click += (_, _) => Close(null);
        Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        Content = new StackPanel
        {
            Margin = new(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = question, Classes = { "heading" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                name,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } },
            },
        };
    }

    public static Task<string?> AskAsync(Window owner, string question, string hint, string suggestion, string action) =>
        new NameDialog(question, hint, suggestion, action).ShowDialog<string?>(owner);
}
