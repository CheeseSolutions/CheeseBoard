using Avalonia.Controls;
using Avalonia.Layout;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>"Recover … ?" after a crash: Recover, or Discard the autosave. Closing the dialog keeps it for next time.</summary>
internal sealed class RecoverDialog : Window
{
    private RecoverDialog(Recovery recovery)
    {
        Title = CheeseApp.Name;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var recover = new Button { Content = "Recover", IsDefault = true, Classes = { "accent" } };
        var discard = new Button { Content = "Discard" };
        recover.Click += (_, _) => Close(true);
        discard.Click += (_, _) => Close(false);
        // Esc decides nothing: the autosave is offered again next time.
        KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Escape) return;
            e.Handled = true;
            Close(null);
        };
        var from = recovery.Info.OriginalPath is { } path ? $" (from {Path.GetFileName(path)})" : "";
        Content = new StackPanel
        {
            Margin = new(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = $"Recover {recovery.Info.Name}?", Classes = { "heading" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock
                {
                    Text = $"CheeseBoard closed without saving it{from}. The autosave is from {recovery.Info.SavedAt.LocalDateTime:g}; recover it and save it to keep it.",
                    Classes = { "muted" },
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { discard, recover } },
            },
        };
    }

    /// <summary>True to recover, false to discard, null if the dialog was closed (ask again next time).</summary>
    public static Task<bool?> AskAsync(Window owner, Recovery recovery) => new RecoverDialog(recovery).ShowDialog<bool?>(owner);
}
