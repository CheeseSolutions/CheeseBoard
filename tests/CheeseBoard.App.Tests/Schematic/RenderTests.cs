using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Connectivity;

namespace CheeseBoard.App.Tests.Schematic;

/// <summary>
/// Renders the editor for real (Skia, headless). Set <c>CHEESEBOARD_SNAPSHOTS</c> to a folder to keep the frames as PNG
/// for a look.
/// </summary>
public sealed class RenderTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [AvaloniaTheory]
    [InlineData("class-a", "Dark")]
    [InlineData("class-a", "Light")]
    [InlineData("gallery", "Dark")]
    public void Renders(string sample, string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        viewModel.Document.Editor.Load(sample == "gallery" ? SampleCircuits.Gallery() : SampleCircuits.ClassAStage());
        var canvas = window.FindControl<SchematicCanvas>("Canvas")!;
        canvas.ZoomToFit();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            using var png = File.Create(Path.Combine(dir, $"{sample}-{theme.ToLowerInvariant()}.png"));
            frame.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        window.Close();
    }

    [AvaloniaFact]
    public void The_sample_has_no_unconnected_pins() => Assert.Empty(SchematicNetlist.Compute(SampleCircuits.ClassAStage()).Unconnected);
}
