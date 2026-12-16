using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using CheeseBoard.App.Layouts;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.App.Tests.Layouts;

/// <summary>
/// Renders a board for real (Skia, headless). Set <c>CHEESEBOARD_SNAPSHOTS</c> to a folder to keep the frames as PNG.
/// </summary>
public sealed class LayoutRenderTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [AvaloniaFact]
    public void The_mounting_and_footprint_boxes_change_the_selected_parts()
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes);
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        viewModel.Document.Editor.Load(Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load());
        var layouts = viewModel.Document.Layouts;
        layouts.AddLayout();
        Pump(layouts.QuickPlaceAsync());
        var mounting = window.FindControl<ComboBox>("MountingBox")!;
        var footprint = window.FindControl<ComboBox>("FootprintBox")!;
        Select("R1", false);
        Assert.Equal("Lying flat", mounting.SelectedItem);

        // Each pick in a box is done, and both boxes show it.
        foreach (var way in (string[])["Standing up", Mounting.OffBoardName, "Lying flat", Mounting.OffBoardName, "Standing up"])
        {
            mounting.SelectedItem = mounting.Items.Single(i => (string?)i == way);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Shows("R1", way);
        }
        footprint.SelectedItem = footprint.Items.OfType<FootprintChoice>().Single(c => c.Id == "axial-r-5");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Shows("R1", "Lying flat");
        Assert.Equal("axial-r-5", Placed("R1").Footprint.Id);

        // Selecting another part changes nothing.
        Select("R2", false);
        Shows("R2", "Lying flat");
        Assert.Equal("axial-r-5", Placed("R1").Footprint.Id);
        Select("C2", false);
        Shows("C2", "Standing up");
        mounting.SelectedItem = "Lying down";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Shows("C2", "Lying down");

        // Several at once, also when they differ so far.
        Select("R1", false);
        mounting.SelectedItem = "Standing up";
        Select("R2", true);
        Assert.Null(mounting.SelectedItem);
        mounting.SelectedItem = Mounting.OffBoardName;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Shows("R1", Mounting.OffBoardName);
        Shows("R2", Mounting.OffBoardName);
        Assert.Equal("Lying down", layouts.MountingOf(Placed("C2").Component.Id));

        PlacedPart Placed(string designator) => layouts.Editor!.Analysis!.Placed.Single(p => p.Component.Designator == designator);

        void Select(string designator, bool add)
        {
            var at = Placed(designator).Pads.First().Hole;
            layouts.Editor!.PointerPressed(at, add ? EditorModifiers.Shift : EditorModifiers.None, 1);
            layouts.Editor.PointerReleased(at);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        void Shows(string designator, string way)
        {
            Assert.Equal(way, layouts.MountingOf(Placed(designator).Component.Id));
            Assert.Equal(way, mounting.SelectedItem);
            if (footprint.IsEffectivelyVisible) Assert.Equal(layouts.SelectedFootprint, footprint.SelectedItem);
        }
    }

    [AvaloniaTheory]
    [InlineData("routed", "Dark")]
    [InlineData("routed", "Light")]
    [InlineData("solder", "Dark")]
    [InlineData("unrouted", "Dark")]
    [InlineData("tube", "Dark")]
    [InlineData("vibrato", "Light")]
    [InlineData("inputs", "Dark")]
    public void Renders(string scene, string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        var file = scene switch
        {
            "tube" => "class-a-tube.cheeseboard",
            "vibrato" => "vibrato.cheeseboard",
            _ => "class-a-transistor.cheeseboard",
        };
        var document = viewModel.Document;
        document.Editor.Load(scene == "inputs" ? Schematic.SampleCircuits.Inputs() : Example.All.Single(e => e.File == file).Load());
        var layouts = document.Layouts;
        layouts.AddLayout();
        if (scene == "vibrato")
        {
            layouts.BoardColumns = 48;
            layouts.BoardRows = 32;
        }
        if (scene == "inputs")
        {
            layouts.BoardColumns = 60;
            layouts.BoardRows = 40;
        }
        Pump(layouts.QuickPlaceAsync());
        Assert.Empty(layouts.Editor!.Analysis!.Unplaced);
        if (scene is not ("unrouted" or "inputs"))
        {
            Pump(layouts.AutorouteAsync());
            Assert.True(layouts.Editor.Analysis!.IsDone, string.Join("\n", layouts.Editor.Analysis.Problems.Select(p => p.Message)));
        }
        var editor = layouts.Editor;
        editor.SolderSide = scene == "solder";
        document.ProblemsOpen = scene == "unrouted";
        // Hover a transistor lead: its net lights up.
        if (editor.Analysis!.Placed.FirstOrDefault(p => p.Component.Designator == "Q1") is { } q1)
        {
            var board = window.FindControl<LayoutCanvas>("Board")!;
            board.ZoomToFit();
            var lead = q1.Pads.First().Hole;
            window.MouseMove(board.TranslatePoint(board.ToScreen(lead), window)!.Value);
        }
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            using var png = File.Create(Path.Combine(dir, $"board-{scene}-{theme.ToLowerInvariant()}.png"));
            frame.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("starter.cheeseboard", "Dark")]
    [InlineData("class-a-transistor.cheeseboard", "Dark")]
    [InlineData("class-a-tube.cheeseboard", "Dark")]
    [InlineData("vibrato.cheeseboard", "Light")]
    [InlineData("inputs", "Dark")]
    public void Renders_in_3d(string file, string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        var layouts = viewModel.Document.Layouts;
        viewModel.Document.Editor.Load(file == "inputs" ? Schematic.SampleCircuits.Inputs() : Example.All.Single(e => e.File == file).Load());
        if (file == "inputs")
        {
            layouts.AddLayout();
            layouts.BoardColumns = 60;
            layouts.BoardRows = 40;
            Pump(layouts.QuickPlaceAsync());
        }
        layouts.Selected = layouts.Views[1];
        layouts.Show3D = true;
        Assert.NotNull(layouts.Scene);
        var view = window.FindControl<BoardView3D>("View3D")!;
        Assert.True(view.IsVisible);
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            using var png = File.Create(Path.Combine(dir, $"3d-{Path.GetFileNameWithoutExtension(file)}-{theme.ToLowerInvariant()}.png"));
            frame.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        // Close up: the parts' shapes, their leads and the holes.
        view.ZoomBy(2.6);
        var close = window.CaptureRenderedFrame();
        Assert.NotNull(close);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is { Length: > 0 } near)
        {
            using var png = File.Create(Path.Combine(near, $"3d-{Path.GetFileNameWithoutExtension(file)}-{theme.ToLowerInvariant()}-close.png"));
            close.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        view.ZoomBy(1 / 2.6);
        // And from underneath: the solder side, the wire and the leads' ends.
        view.Orbit(0.4, -2.5);
        var below = window.CaptureRenderedFrame();
        Assert.NotNull(below);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is { Length: > 0 } under)
        {
            using var png = File.Create(Path.Combine(under, $"3d-{Path.GetFileNameWithoutExtension(file)}-{theme.ToLowerInvariant()}-below.png"));
            below.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        // Exports from the app write the file.
        var glb = Path.Combine(_home, "board.glb");
        Assert.True(layouts.Export3D(layouts.GlbExporter, glb));
        Assert.True(new FileInfo(glb).Length > 1000);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(LayoutKind.Stripboard, "class-a-transistor.cheeseboard", "Light")]
    [InlineData(LayoutKind.Stripboard, "tremolo.cheeseboard", "Dark")]
    [InlineData(LayoutKind.Breadboard, "class-a-transistor.cheeseboard", "Light")]
    [InlineData(LayoutKind.Breadboard, "class-a-tube.cheeseboard", "Dark")]
    [InlineData(LayoutKind.Breadboard, "tremolo.cheeseboard", "Dark")]
    [InlineData(LayoutKind.Pcb, "class-a-transistor.cheeseboard", "Light")]
    [InlineData(LayoutKind.Pcb, "tremolo.cheeseboard", "Dark")]
    public void Renders_other_kinds_of_board(LayoutKind kind, string file, string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        var layouts = viewModel.Document.Layouts;
        viewModel.Document.Editor.Load(Example.All.Single(e => e.File == file).Load());
        layouts.AddLayoutCommand.Execute(kind);
        if (file.StartsWith("tremolo", StringComparison.Ordinal)) (layouts.BoardColumns, layouts.BoardRows) = kind == LayoutKind.Breadboard ? (126, 18) : kind == LayoutKind.Pcb ? (48, 32) : (64, 48);
        if (kind == LayoutKind.Pcb) layouts.BottomFill = "GND";
        Pump(layouts.QuickPlaceAsync());
        Pump(layouts.AutorouteAsync());
        Assert.True(layouts.Editor!.Analysis!.IsDone, string.Join("\n", layouts.Editor.Analysis.Problems.Select(p => p.Message)));
        layouts.CropCommand.Execute(null);
        Assert.True(layouts.Editor.Analysis!.IsDone);
        var board = window.FindControl<LayoutCanvas>("Board")!;
        board.ZoomToFit();
        foreach (var side in (string[])["top", "strips", "3d", "3d-below"])
        {
            layouts.Editor.SolderSide = side == "strips";
            layouts.Show3D = side.StartsWith("3d", StringComparison.Ordinal);
            if (side == "3d-below" && kind != LayoutKind.Breadboard) window.FindControl<BoardView3D>("View3D")!.Orbit(0.4, -2.5);
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is not { Length: > 0 } dir) continue;
            Directory.CreateDirectory(dir);
            using var png = File.Create(Path.Combine(dir, $"{kind}-{Path.GetFileNameWithoutExtension(file)}-{side}.png"));
            frame.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            File.WriteAllText(Path.Combine(dir, $"{kind}-{Path.GetFileNameWithoutExtension(file)}.svg"), BoardPrint.Svg(layouts.Editor.Project, layouts.Editor.Layout!));
        }
        window.Close();
    }

    [AvaloniaFact]
    public void The_new_board_menu_adds_each_kind()
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes);
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        window.FindControl<TabItem>("LayoutTab")!.IsSelected = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var button = window.FindControl<Ui.RibbonButton>("AddBoardButton")!;
        var kinds = Enum.GetValues<LayoutKind>();
        for (var i = 0; i < kinds.Length; ++i)
        {
            var menu = Assert.IsType<MenuFlyout>(button.Flyout);
            menu.ShowAt(button);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var item = Assert.IsType<MenuItem>(menu.Items[i]);
            Assert.True(item.Command!.CanExecute(item.CommandParameter));
            item.Command.Execute(item.CommandParameter);
            menu.Hide();
            Assert.Equal(kinds[i], viewModel.Document.Layouts.Editor!.Layout!.Kind);
        }
        window.Close();
    }

    // Runs the UI thread's queue until the task is done (its continuations need that thread).
    private static void Pump(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted)
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }

    [AvaloniaFact]
    public void Quick_place_and_autoroute_finish_the_transistor_amp()
    {
        var schematic = new SchematicEditor(Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load());
        var layouts = new LayoutsViewModel(schematic);
        layouts.AddLayout();
        Pump(layouts.QuickPlaceAsync());
        Pump(layouts.AutorouteAsync());
        Assert.True(layouts.Editor!.Analysis!.IsDone);
        Assert.StartsWith("Routed every net", layouts.AutoStatus, StringComparison.Ordinal);
        Assert.All(layouts.Editor.Layout!.Wires, w => Assert.Equal(WireOrigin.Auto, w.Origin));
        schematic.Undo();
        Assert.Empty(layouts.Editor.Layout!.Wires);
    }
}
