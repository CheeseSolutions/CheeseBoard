using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App.Tests;

/// <summary>The ribbon keeps one height whichever tab is open, so the canvas does not jump.</summary>
public sealed class RibbonTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [AvaloniaFact]
    public void Every_tab_has_the_same_height()
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var window = new MainWindow(app, new MainViewModel(app, ((App)Application.Current!).Themes)) { Width = 1280, Height = 800 };
        window.Show();
        var ribbon = window.FindControl<TabControl>("Ribbon")!;
        var heights = new List<double>();
        for (var i = 0; i < ribbon.ItemCount; ++i)
        {
            ribbon.SelectedIndex = i;
            window.UpdateLayout();
            heights.Add(ribbon.Bounds.Height);
        }
        Assert.All(heights, h => Assert.Equal(heights[0], h, 0.5));
        // And no taller than the SCHEMATIC tab needs: the minimum matches its tallest group.
        Assert.Equal(113, heights[0], 0.5);
        window.Close();
    }
}
