using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CheeseBoard.Core.Library;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App.Scripts;

/// <summary>Shows the scripts of a project from elsewhere and asks whether they may run.</summary>
internal sealed class ScriptTrustDialog : Window
{
    public ScriptTrustDialog(IReadOnlyList<Part> parts)
    {
        Title = CheeseApp.Name;
        (Width, Height, MinWidth, MinHeight) = (760, 600, 420, 320);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable(ThemeKeys.Surface));
        var allow = new Button { Content = parts.Count == 1 ? "Allow it to run" : "Allow them to run" };
        var leave = new Button { Content = "Leave idle", IsCancel = true, IsDefault = true, Classes = { "accent" } };
        allow.Click += (_, _) => Close(true);
        leave.Click += (_, _) => Close(false);
        // Wrapped, so nothing hides far to the right.
        var code = new CodeBox(parts[0].Script ?? "") { IsReadOnly = true, WordWrap = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0), Children = { allow, leave } };
        var heading = new StackPanel
        {
            Spacing = 8,
            Margin = new(0, 0, 0, 12),
            Children =
            {
                new TextBlock { Text = parts.Count == 1 ? $"Run the script of {parts[0].Name}?" : "Run these scripts?", Classes = { "heading" } },
                new TextBlock
                {
                    Text = "A script is a program: it can do anything you can, such as reading and deleting your files. Allow it only if you trust whoever made this project, or understand the code.",
                    TextWrapping = TextWrapping.Wrap,
                },
            },
        };
        if (parts.Count > 1)
        {
            var which = new ComboBox { ItemsSource = parts.Select(p => p.Name).ToList(), SelectedIndex = 0, MinWidth = 220 };
            which.SelectionChanged += (_, _) => code.Text = parts[Math.Max(0, which.SelectedIndex)].Script ?? "";
            heading.Children.Add(which);
        }
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        var frame = new Border { BorderThickness = new(1), Child = code };
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable(ThemeKeys.Border));
        Content = new DockPanel { Margin = new(20), Children = { heading, buttons, frame } };
    }

    public static async Task<bool> AskAsync(Window owner, IReadOnlyList<Part> parts) => await new ScriptTrustDialog(parts).ShowDialog<bool?>(owner) ?? false;
}
