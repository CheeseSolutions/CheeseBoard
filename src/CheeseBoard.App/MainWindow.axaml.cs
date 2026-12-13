using Avalonia.Controls;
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
        Opened += async (_, _) =>
        {
            viewModel.Updates.ShowWhatsNewIfUpdated();
            viewModel.CheckMenuEntry();
            await viewModel.Updates.CheckOnStartAsync();
        };
    }
}
