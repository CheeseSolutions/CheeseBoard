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
    [InlineData("starter.cheeseboard", "Dark")]
    [InlineData("class-a-transistor.cheeseboard", "Light")]
    [InlineData("class-a-tube.cheeseboard", "Dark")]
    [InlineData("vibrato.cheeseboard", "Dark")]
    [InlineData("vibrato.cheeseboard", "Light")]
    [InlineData("problems", "Dark")]
    [InlineData("problems", "Light")]
    public void Renders(string sample, string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        viewModel.Document.Editor.Load(sample switch
        {
            "gallery" => SampleCircuits.Gallery(),
            "class-a" => SampleCircuits.ClassAStage(),
            "problems" => Broken(Example.All[0].Load()),
            _ => Example.All.Single(e => e.File == sample).Load(),
        });
        viewModel.Document.ProblemsOpen = sample == "problems";
        var canvas = window.FindControl<SchematicCanvas>("Canvas")!;
        canvas.ZoomToFit();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            using var png = File.Create(Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(sample)}-{theme.ToLowerInvariant()}.png"));
            frame.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        window.Close();
    }

    // The starter with two wires gone and a value mistyped: the Problems panel and the markers have something to show.
    private static CheeseBoard.Core.Documents.Project Broken(CheeseBoard.Core.Documents.Project project) => project with
    {
        Schematic = project.Schematic with
        {
            Wires = project.Schematic.Wires.RemoveRange(0, 2),
            Components = [.. project.Schematic.Components.Select(c => c.Designator == "R3" ? c with { Value = "lots" } : c)],
        },
    };

    [AvaloniaFact]
    public void Every_example_is_in_the_app_and_wired() =>
        Assert.All(Example.All, e => Assert.Empty(SchematicNetlist.Compute(e.Load()).Unconnected));

    [AvaloniaFact]
    public void The_sample_has_no_unconnected_pins() => Assert.Empty(SchematicNetlist.Compute(SampleCircuits.ClassAStage()).Unconnected);
}
