using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

public sealed partial class MainWindow : Window
{
    /// <summary>For the previewer.</summary>
    public MainWindow()
    {
        InitializeComponent();
        // The suite's window chrome (CheeseSolutions.Avalonia, CheeseHub ADR 0018): drag and double-click the title
        // area, resize at the edges, an outline on Linux; macOS keeps its traffic lights at the left.
        CheeseWindowChrome.MakeBorderless(this);
        CheeseWindowChrome.TitleBar(this, TitleBarDrag);
        CheeseWindowChrome.ResizeGrips(this, RootPanel);
        CheeseWindowChrome.Outline(this, Frame);
        TitleRow.Padding = CheeseWindowChrome.TitleBarInset;
    }

    internal MainWindow(AppMain app, MainViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
        viewModel.OpenUrl = url => Launcher.LaunchUriAsync(new Uri(url));
        // The window reopens where it was.
        WindowPlacement.Track(this, app.Settings.Settings.Window, placement =>
        {
            app.Settings.Settings.Window = placement;
            app.Settings.Save();
        });
        WireDocument(viewModel);
        Opened += async (_, _) =>
        {
            viewModel.Updates.ShowWhatsNewIfUpdated();
            viewModel.CheckMenuEntry();
            await viewModel.Updates.CheckOnStartAsync();
        };
    }

    private static readonly FilePickerFileType ProjectFiles = new("CheeseBoard project") { Patterns = ["*" + ProjectFile.Extension] };

    private void WireDocument(MainViewModel viewModel)
    {
        var document = viewModel.Document;
        document.PickOpenPath = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open project", FileTypeFilter = [ProjectFiles] });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        };
        document.PickSavePath = async name =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save project",
                SuggestedFileName = name + ProjectFile.Extension,
                DefaultExtension = ProjectFile.Extension,
                FileTypeChoices = [ProjectFiles],
            });
            return file?.TryGetLocalPath();
        };
        document.PickExportPath = async (name, exporter) =>
        {
            var type = new FilePickerFileType(exporter.Name) { Patterns = ["*" + exporter.Extension] };
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export " + exporter.Name,
                SuggestedFileName = name + exporter.Extension,
                DefaultExtension = exporter.Extension,
                FileTypeChoices = [type],
            });
            return file?.TryGetLocalPath();
        };
        document.AskSaveChanges = name => SaveChangesDialog.AskAsync(this, name);
        // Closing with unsaved changes asks first; the close is retried once the user decided.
        var closeConfirmed = false;
        Closing += async (_, e) =>
        {
            if (closeConfirmed || !document.Editor.History.IsDirty) return;
            e.Cancel = true;
            if (await document.ConfirmDiscardAsync())
            {
                closeConfirmed = true;
                Close();
            }
        };
        document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(document.Message)) viewModel.Notify(document.Message ?? "");
        };
        LabelMore.Flyout = NameFlyout("Label name", document.LabelPresets, document.NetLabelCommand, "Other name");
        SupplyMore.Flyout = NameFlyout("Supply net (its voltage)", document.SupplyPresets, document.SupplyCommand, "Other, e.g. +15V");
        var examples = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var example in document.Examples)
        {
            var item = new MenuItem { Header = example.Title, Command = document.OpenExampleCommand, CommandParameter = example };
            ToolTip.SetTip(item, example.Description);
            examples.Items.Add(item);
        }
        ExamplesButton.Flyout = examples;
        FitButton.Click += (_, _) => Canvas.ZoomToFit();
        ZoomInButton.Click += (_, _) => Canvas.ZoomBy(1.25);
        ZoomOutButton.Click += (_, _) => Canvas.ZoomBy(1 / 1.25);
        // A click on a problem selects what it is about and pans to it.
        ProblemList.SelectionChanged += (_, _) =>
        {
            if (ProblemList.SelectedItem is ProblemItem item) document.ShowProblemCommand.Execute(item);
        };
        // A click on a part puts it on the place tool; the list keeps no selection, so the same part can be clicked again.
        PartList.SelectionChanged += (_, _) =>
        {
            if (PartList.SelectedItem is not Part part) return;
            document.PlaceCommand.Execute(part);
            PartList.SelectedItem = null;
            Canvas.Focus();
        };
        KeyDown += (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta)) return;
            switch (e.Key)
            {
                case Key.N:
                    document.NewCommand.Execute(null);
                    break;
                case Key.O:
                    document.OpenCommand.Execute(null);
                    break;
                case Key.S when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                    document.SaveAsCommand.Execute(null);
                    break;
                case Key.S:
                    document.SaveCommand.Execute(null);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        };
    }

    /// <summary>The ▾ menu of a named tool: preset names, and a box for another one; picking one starts the tool.</summary>
    private Flyout NameFlyout(string title, IReadOnlyList<string> presets, ICommand pick, string placeholder)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Pick(string name)
        {
            pick.Execute(name);
            flyout.Hide();
            Canvas.Focus();
        }
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 200 };
        foreach (var name in presets)
        {
            var button = new Button { Content = name, Margin = new Thickness(0, 0, 4, 4), MinWidth = 56, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => Pick(name);
            buttons.Children.Add(button);
        }
        var other = new TextBox { PlaceholderText = placeholder };
        other.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || other.Text is not { } text || text.Trim().Length == 0) return;
            Pick(text);
            other.Text = "";
            e.Handled = true;
        };
        flyout.Content = new StackPanel
        {
            Spacing = 6,
            Width = 200,
            Children = { new TextBlock { Text = title, Classes = { "muted" } }, buttons, other },
        };
        return flyout;
    }
}
