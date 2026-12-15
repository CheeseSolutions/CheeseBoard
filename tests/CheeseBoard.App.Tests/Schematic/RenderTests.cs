using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using CheeseBoard.App.Schematic;
using CheeseBoard.App.Scripts;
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

    private static string LibraryFile(string name) => Path.Combine(Repo(), "tests", "CheeseBoard.Formats.Tests", "Libraries", name);

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir.FullName, "samples"))) dir = dir.Parent ?? throw new DirectoryNotFoundException("samples/ not found above the test folder");
        return dir.FullName;
    }

    /// <summary>Importing: the choice of parts, then the imported ones in the panel and on the drawing.</summary>
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Importing_parts(string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        // Real libraries for a look, if there are any: CHEESEBOARD_IMPORT is a folder with them.
        IReadOnlyList<string> files = Environment.GetEnvironmentVariable("CHEESEBOARD_IMPORT") is { Length: > 0 } folder
            ? Directory.GetFiles(folder) : [LibraryFile("Test.kicad_sym"), LibraryFile("TO-TEST.kicad_mod"), LibraryFile("models.lib")];
        var library = viewModel.Document.Library;
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        library.PickImportPaths = () => Task.FromResult(files);
        library.ChooseParts = import =>
        {
            var choice = new ImportViewModel(import);
            var dialog = new ImportDialog(choice);
            dialog.Show();
            if (choice.Ticked.Count == 0)
            {
                foreach (var item in choice.Shown.Where((_, i) => i % 97 == 0)) item.IsTicked = true;
            }
            Keep(dialog, $"import-dialog-{theme.ToLowerInvariant()}");
            dialog.Close();
            return Task.FromResult<IReadOnlyList<CheeseBoard.Core.Library.Part>?>(choice.Ticked);
        };
        await library.ImportCommand.ExecuteAsync(null);
        Assert.NotEmpty(library.Mine.Parts);
        Assert.Equal("My parts", library.Source);
        Assert.Equal(library.Mine.Parts, library.Parts);

        viewModel.LibraryOpen = true;
        var (x, y) = (0L, 0L);
        foreach (var part in library.Mine.Parts.Take(12))
        {
            viewModel.Document.Editor.BeginPlace(part);
            viewModel.Document.Editor.PointerPressed(new(x * 40 * Core.Geometry.Units.SchematicGrid, y * 26 * Core.Geometry.Units.SchematicGrid), 1000, EditorModifiers.None);
            if (++x == 4) (x, y) = (0, y + 1);
        }
        viewModel.Document.Editor.SelectTool(SchematicTool.Select);
        window.FindControl<SchematicCanvas>("Canvas")!.ZoomToFit();
        Keep(window, $"import-placed-{theme.ToLowerInvariant()}");

        // Another start finds them again.
        using var again = AppMain.Start(paths, new NoUpdateService());
        Assert.Equal(library.Mine.Parts.Select(p => p.Id), new MainViewModel(again, ((App)Application.Current!).Themes).Document.Library.Mine.Parts.Select(p => p.Id));
        library.RemoveCommand.Execute(library.Mine.Parts[0]);
        Assert.Equal(library.Mine.Parts.Length, library.Parts.Count);
        window.Close();
    }

    /// <summary>Snippets: the panel, one saved from an example and put into a new project with a board.</summary>
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Using_snippets(string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        var document = viewModel.Document;
        var snippets = document.Snippets;
        Assert.False(snippets.SaveSelectionCommand.CanExecute(null));
        Assert.True(document.Open(Path.Combine(Repo(), "samples", "class-a-transistor.cheeseboard")), document.Message);
        document.Editor.KeyPressed("A", EditorModifiers.Control);
        snippets.AskName = suggestion =>
        {
            var dialog = new NameDialog("Save the selection as a snippet", "Its name, such as Input buffer", "Class-A stage", "Save");
            dialog.Show();
            Keep(dialog, $"snippet-name-{theme.ToLowerInvariant()}");
            dialog.Close();
            return Task.FromResult<string?>("Class-A stage");
        };
        await snippets.SaveSelectionCommand.ExecuteAsync(null);
        Assert.Equal("Class-A stage", snippets.Items[0].Name);
        Assert.Contains("board layout", snippets.Items[0].Description, StringComparison.Ordinal);

        document.Editor.Load(Core.Documents.Project.Empty.WithLayout(Core.Layouts.Layout.Create("Perfboard", new(60, 40))));
        snippets.Tab = 1;
        window.UpdateLayout();
        var list = window.FindControl<ListBox>("SnippetList")!;
        foreach (var _ in (int[])[1, 2]) list.SelectedIndex = 0;
        list.SelectedItem = snippets.Items.Single(i => i.Name == "Op-amp, non-inverting");
        Keep(window, $"snippets-{theme.ToLowerInvariant()}");
        document.Layouts.Selected = document.Layouts.Views[1];
        Keep(window, $"snippets-board-{theme.ToLowerInvariant()}");
        var layout = document.Editor.Project.Layouts[0];
        Assert.Equal(2 * snippets.Items[0].Snippet.Layouts[0].Parts.Length, layout.Parts.Count(p => p.Placement is not null));

        snippets.Confirm = (_, _, _) => Task.FromResult(true);
        await snippets.DeleteCommand.ExecuteAsync(snippets.Items[0]);
        Assert.DoesNotContain(snippets.Items, i => i.File is not null);
        window.Close();
    }

    /// <summary>Scripts: a macro in the editor and run, a part built from one, and a project whose scripts come from elsewhere.</summary>
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Using_scripts(string theme)
    {
        var name = theme.ToLowerInvariant();
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        var document = viewModel.Document;
        var scripts = document.Scripts;
        document.Open(Path.Combine(Repo(), "samples", "class-a-transistor.cheeseboard"));

        // A macro: from an example, changed, run, saved.
        ScriptEditorWindow? editor = null;
        scripts.OpenEditor = session =>
        {
            editor = new ScriptEditorWindow(scripts, session) { Width = 980, Height = 640 };
            editor.Show();
        };
        scripts.AskName = _ => Task.FromResult<string?>("Louder");
        scripts.EditMacroCommand.Execute(scripts.Examples.Single(e => e.Name == "Tolerances"));
        editor!.Code += "\nFind(\"R1\").Value = \"82k\";\n";
        await editor.SaveAsync();
        Assert.Equal("Louder", Assert.Single(scripts.Mine()).Name);
        await editor.RunAsync();
        await SettleAsync();
        Keep(editor, $"script-macro-{name}");
        Assert.Equal("82k", document.Editor.Project.Schematic.FindByDesignator("R1")!.Value);
        document.Editor.Undo();
        Assert.NotEqual("82k", document.Editor.Project.Schematic.FindByDesignator("R1")!.Value);
        editor.Code = "var n = 5;\nFind(\"R1\").Volume = n;\nPrint(undefined);\n";
        await editor.RunAsync();
        await SettleAsync();
        Keep(editor, $"script-errors-{name}");
        Assert.Equal(2, editor.Code.Split("Print")[0].Count(c => c == '='));
        await editor.SaveAsync();
        editor.Close();

        // A part: built, then placed, then changed wherever it is.
        scripts.AddPartCommand.Execute(scripts.PartExamples.Single(e => e.Name == "LFO"));
        await editor.RunAsync();
        await SettleAsync();
        Keep(editor, $"script-part-{name}");
        var lfo = Assert.Single(document.Library.Mine.Parts);
        document.Editor.Load(Core.Documents.Project.Empty);
        document.Editor.Do(Core.Editing.SchematicEdits.AddComponent(lfo, new(Core.Geometry.Point.Zero), Core.Documents.ComponentId.New()));
        editor.Code = editor.Code.Replace("Number(2)", "Number(3)", StringComparison.Ordinal);
        await editor.RunAsync();
        Assert.Contains("Number(3)", document.Editor.Project.Library.Single().Script, StringComparison.Ordinal);
        Assert.Contains("Number(3)", document.Library.Mine.Parts.Single().Script, StringComparison.Ordinal);
        Assert.False(scripts.AsksTrust);
        editor.Close();

        // Someone else's project: the same part with a script nobody here has seen.
        var foreign = document.Library.Mine.Parts.Single() with { Script = document.Library.Mine.Parts.Single().Script + "// not from here\n" };
        var project = Core.Documents.Project.Empty.WithPart(foreign);
        project = Scripting.ScriptHost.RunMacro("""
            var u = Add("LFO", "5Hz");
            var (v, led, r) = (Add("Battery", "9V"), Add("LED"), Add("Resistor", "1k"));
            Connect("+9V", $"{v.Name}.1", $"{u.Name}.V+");
            Connect("GND", $"{v.Name}.2", $"{u.Name}.GND", $"{u.Name}.RATE", $"{led.Name}.K");
            Connect("TRI", $"{u.Name}.TRI");
            Connect("SQR", $"{u.Name}.SQR", $"{r.Name}.1");
            Connect("LED", $"{r.Name}.2", $"{led.Name}.A");
            Redraw();
            """, project, cancel: TestContext.Current.CancellationToken);
        document.Editor.Load(project);
        Assert.True(scripts.AsksTrust);
        Canvas(window).ZoomToFit();
        window.FindControl<TabControl>("Ribbon")!.SelectedItem = window.FindControl<TabItem>("ScriptsTab");
        Keep(window, $"script-trust-{name}");
        scripts.AskTrust = parts =>
        {
            var dialog = new ScriptTrustDialog(parts);
            dialog.Show();
            Keep(dialog, $"script-review-{name}");
            dialog.Close();
            return Task.FromResult(true);
        };
        document.Simulation.IsRunning = true;
        document.Simulation.Speed = document.Simulation.Speeds[0];
        await scripts.ReviewCommand.ExecuteAsync(null);
        Assert.False(scripts.AsksTrust);
        document.Simulation.ToggleProbe("TRI");
        document.Simulation.ToggleProbe("SQR");
        document.Simulation.Timebase = document.Simulation.Timebases[4];
        var until = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < until && !(document.Simulation.Trace.Times.Length > 0 && document.Editor.Frame is { Time: > 1 }))
        {
            document.Simulation.Poll();
            await Task.Delay(30, TestContext.Current.CancellationToken);
        }
        Keep(window, $"script-running-{name}");
        Assert.Null(document.Simulation.Error);
        Assert.Null(document.Simulation.Warning);
        document.Simulation.IsRunning = false;

        // It is remembered.
        Assert.True(new Scripting.ScriptTrust(Path.Combine(paths.Data, Scripting.ScriptTrust.FileName)).IsTrusted(foreign.Script!));
        window.Close();
    }

    private static SchematicCanvas Canvas(Window window) => window.FindControl<SchematicCanvas>("Canvas")!;

    // The compiler's messages come half a second after the typing.
    private static async Task SettleAsync()
    {
        await Task.Delay(900, TestContext.Current.CancellationToken);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await Task.Delay(1500, TestContext.Current.CancellationToken);
    }

    /// <summary>Another program's circuit opened as a project, and an example drawn anew.</summary>
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Importing_schematics(string theme)
    {
        var paths = new AppPaths(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));
        using var app = AppMain.Start(paths, new NoUpdateService());
        var viewModel = new MainViewModel(app, ((App)Application.Current!).Themes) { SelectedTheme = theme };
        var window = new MainWindow(app, viewModel) { Width = 1280, Height = 800 };
        window.Show();
        var document = viewModel.Document;
        IReadOnlyList<string> notes = [];
        document.ShowNotes = (title, list) =>
        {
            notes = list;
            var dialog = new NotesDialog(title, list);
            dialog.Show();
            Keep(dialog, $"schematic-import-notes-{theme.ToLowerInvariant()}");
            dialog.Close();
            return Task.CompletedTask;
        };
        foreach (var file in new[] { "stage.asc", "stage.net" })
        {
            Assert.True(document.Open(LibraryFile(file)), document.Message);
            Assert.NotEmpty(notes);
            Assert.Null(document.FilePath);
            Assert.True(document.Editor.History.IsDirty);
            Keep(window, $"schematic-import-{Path.GetExtension(file)[1..]}-{theme.ToLowerInvariant()}");
        }

        Assert.True(document.Open(Path.Combine(Repo(), "samples", "vibrato.cheeseboard")), document.Message);
        var before = document.Editor.Project;
        document.RedrawCommand.Execute(null);
        Assert.NotEqual(before.Schematic, document.Editor.Project.Schematic);
        window.FindControl<SchematicCanvas>("Canvas")!.ZoomToFit();
        Keep(window, $"schematic-redrawn-{theme.ToLowerInvariant()}");
        document.Editor.Undo();
        Assert.Same(before, document.Editor.Project);
        window.Close();
    }

    private static void Keep(Window window, string name)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_SNAPSHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        using var png = File.Create(Path.Combine(dir, name + ".png"));
        frame.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [AvaloniaTheory]
    [InlineData("class-a", "Dark")]
    [InlineData("class-a", "Light")]
    [InlineData("gallery", "Dark")]
    [InlineData("starter.cheeseboard", "Dark")]
    [InlineData("class-a-transistor.cheeseboard", "Light")]
    [InlineData("class-a-tube.cheeseboard", "Dark")]
    [InlineData("vibrato.cheeseboard", "Dark")]
    [InlineData("tremolo.cheeseboard", "Dark")]
    [InlineData("vibrato.cheeseboard", "Light")]
    [InlineData("problems", "Dark")]
    [InlineData("problems", "Light")]
    [InlineData("live", "Dark")]
    [InlineData("live", "Light")]
    [InlineData("currents", "Dark")]
    [InlineData("currents", "Light")]
    [InlineData("inputs", "Dark")]
    [InlineData("inputs", "Light")]
    [InlineData("tremolo-live", "Dark")]
    [InlineData("analysis-response", "Dark")]
    [InlineData("analysis-family", "Light")]
    [InlineData("analysis-family", "Dark")]
    [InlineData("analysis-rest", "Dark")]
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
            "inputs" => SampleCircuits.Inputs(),
            "analysis-response" or "analysis-rest" => Example.All.Single(e => e.File == "class-a-tube.cheeseboard").Load(),
            "analysis-family" => Example.All.Single(e => e.File == "tremolo.cheeseboard").Load(),
            "tremolo-live" => Example.All.Single(e => e.File == "tremolo.cheeseboard").Load(),
            "class-a" => SampleCircuits.ClassAStage(),
            "problems" => Broken(Example.All[0].Load()),
            "live" => Example.All.Single(e => e.File == "vibrato.cheeseboard").Load(),
            "currents" => Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load(),
            _ => Example.All.Single(e => e.File == sample).Load(),
        });
        viewModel.Document.ProblemsOpen = sample == "problems";
        var canvas = window.FindControl<SchematicCanvas>("Canvas")!;
        canvas.ZoomToFit();
        if (sample == "live") RunLive(window, viewModel, canvas);
        if (sample == "currents") RunWithGenerator(window, viewModel);
        if (sample is "inputs" or "tremolo-live") Operate(window, viewModel);
        if (sample.StartsWith("analysis", StringComparison.Ordinal)) Analyse(window, viewModel, canvas, sample);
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

    // Runs the vibrato until it is live, then hovers the LFO net's label for a readout.
    private static void RunLive(Window window, MainViewModel viewModel, SchematicCanvas canvas)
    {
        var sim = viewModel.Document.Simulation;
        sim.Speed = sim.Speeds[0];
        sim.Timebase = sim.Timebases[4];
        sim.ToggleProbe("LFO");
        sim.ToggleProbe("OUT");
        sim.IsRunning = true;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (viewModel.Document.Editor.Frame is not { WarmingUp: false } || sim.Controls.Count == 0 || sim.Trace.Times.Length == 0
            || sim.Trace.Times[^1] - sim.Trace.Times[0] < 0.45)
        {
            Assert.True(DateTime.UtcNow < deadline, sim.Status);
            Thread.Sleep(20);
            sim.Poll();
        }
        window.FindControl<TabControl>("Ribbon")!.SelectedIndex = 1;
        var label = viewModel.Document.Editor.Project.Schematic.Labels.First(l => l.Name == "LFO");
        window.MouseMove(canvas.TranslatePoint(canvas.ToScreen(label.Position), window)!.Value, Avalonia.Input.RawInputModifiers.None);
    }

    // Opens the Analysis panel and waits for its answer; hovers the chart for a readout.
    private static void Analyse(Window window, MainViewModel viewModel, SchematicCanvas canvas, string sample)
    {
        var analysis = viewModel.Document.Analysis;
        window.FindControl<TabControl>("Ribbon")!.SelectedIndex = 1;
        analysis.IsOpen = true;
        analysis.Refresh();
        if (sample == "analysis-family") analysis.Vary = analysis.Variables.Single(v => v.Label.StartsWith("VOL", StringComparison.Ordinal));
        if (sample == "analysis-rest") analysis.Analysis = analysis.Choices[2];
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (sample switch { "analysis-family" => analysis.Legend.Length == 0, "analysis-rest" => analysis.Rows.Length == 0, _ => analysis.Chart.Curves.Length == 0 })
        {
            Assert.True(DateTime.UtcNow < deadline, analysis.Summary);
            Thread.Sleep(20);
            analysis.Refresh();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        canvas.ZoomToFit();
        var chart = window.FindControl<ChartView>("AnalysisChart")!;
        if (chart.IsVisible) window.MouseMove(chart.TranslatePoint(new Point(chart.Bounds.Width * 0.4, 60), window)!.Value, Avalonia.Input.RawInputModifiers.None);
    }

    // Runs the circuit and moves every control off its starting place.
    private static void Operate(Window window, MainViewModel viewModel)
    {
        var sim = viewModel.Document.Simulation;
        sim.IsRunning = true;
        void Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < deadline, sim.Status);
                Thread.Sleep(20);
                sim.Poll();
            }
        }
        Until(() => viewModel.Document.Editor.Frame is { WarmingUp: false } && sim.HasControls);
        foreach (var control in sim.Controls) control.Position = 0.8;
        foreach (var signal in sim.Signals) signal.Spec = signal.Spec with { Waveform = CheeseBoard.Core.Values.Waveform.Triangle, Amplitude = 2 };
        var time = viewModel.Document.Editor.Frame!.Time;
        Until(() => viewModel.Document.Editor.Frame!.Time > time);
        window.FindControl<TabControl>("Ribbon")!.SelectedIndex = 1;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    // Runs the transistor stage with its signal source selected: current dots and the generator's settings.
    private static void RunWithGenerator(Window window, MainViewModel viewModel)
    {
        var sim = viewModel.Document.Simulation;
        var editor = viewModel.Document.Editor;
        sim.IsRunning = true;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (editor.Frame is not { WarmingUp: false })
        {
            Assert.True(DateTime.UtcNow < deadline, sim.Status);
            Thread.Sleep(20);
            sim.Poll();
        }
        // Let the dots move a little (they advance with the wall clock between frames).
        for (var i = 0; i < 10; ++i)
        {
            Thread.Sleep(30);
            sim.Poll();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        window.FindControl<TabControl>("Ribbon")!.SelectedIndex = 1;
        var v1 = editor.Project.Schematic.Components.Single(c => c.Designator == "V1");
        editor.PointerPressed(v1.Placement.Offset, CheeseBoard.Core.Geometry.Units.FromMm(0.5), EditorModifiers.None);
        editor.PointerReleased(v1.Placement.Offset);
        Assert.True(viewModel.Document.IsSignalSelected);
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
