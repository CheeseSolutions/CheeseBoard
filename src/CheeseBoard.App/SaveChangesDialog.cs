using Avalonia.Controls;
using Avalonia.Layout;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>What to do with unsaved changes.</summary>
public enum SaveChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>"Save changes to …?" with Save, Don't save and Cancel.</summary>
internal sealed class SaveChangesDialog : Window
{
    private SaveChangesDialog(string documentName)
    {
        Title = CheeseApp.Name;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var save = new Button { Content = "Save", IsDefault = true, Classes = { "accent" } };
        var discard = new Button { Content = "Don't save" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        save.Click += (_, _) => Close(SaveChoice.Save);
        discard.Click += (_, _) => Close(SaveChoice.Discard);
        cancel.Click += (_, _) => Close(SaveChoice.Cancel);
        Content = new StackPanel
        {
            Margin = new(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = $"Save changes to {documentName}?", Classes = { "heading" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = "Your changes are lost if you don't save them.", Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { discard, cancel, save } },
            },
        };
    }

    public static async Task<SaveChoice> AskAsync(Window owner, string documentName) =>
        await new SaveChangesDialog(documentName).ShowDialog<SaveChoice?>(owner) ?? SaveChoice.Cancel;
}
