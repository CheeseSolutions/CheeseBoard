using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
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
}
