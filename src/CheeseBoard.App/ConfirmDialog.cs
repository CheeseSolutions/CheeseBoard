using Avalonia.Controls;
using Avalonia.Layout;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>A yes-or-no question before a destructive action: the action's button and Cancel (the default).</summary>
internal sealed class ConfirmDialog : Window
{
    private ConfirmDialog(string question, string detail, string action)
    {
        Title = CheeseApp.Name;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var confirm = new Button { Content = action, Classes = { "accent" } };
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true };
        confirm.Click += (_, _) => Close(true);
        cancel.Click += (_, _) => Close(false);
        Content = new StackPanel
        {
            Margin = new(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = question, Classes = { "heading" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = detail, Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, confirm } },
            },
        };
    }

    public static async Task<bool> AskAsync(Window owner, string question, string detail, string action) =>
        await new ConfirmDialog(question, detail, action).ShowDialog<bool?>(owner) ?? false;
}
