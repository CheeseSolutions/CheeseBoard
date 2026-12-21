using System.Globalization;
using System.Reflection;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.ThreeD;
using CheeseBoard.Core.Values;
using CheeseBoard.Formats;
using CheeseBoard.Scripting;
using CheeseBoard.Simulation;

const string Usage = """
    usage: cheeseboard-cli <command> [arguments]

      info <file.cheeseboard>   the project's components and parts
      nets <file.cheeseboard>   the nets derived from the schematic, and unconnected pins
      check <file.cheeseboard>  the electrical rules check; exit code 1 on errors
      netlist <file.cheeseboard> [--format spice|kicad] [-o <out>]
                                a SPICE (default) or KiCad netlist, to the file or standard output
      simulate <file.cheeseboard> [--time 50ms] [--probe <net>]... [--interval 100us] [--step 10us] [--power-on] [-o <out>]
                                a time simulation as CSV: time and the probed nets' voltages (default: the named nets)
      listen <file.cheeseboard> -o <out.wav> [--probe <net>] [--time 3s] [--input <in.wav>]
                                a net's signal as sound (default: OUT), normalised, as a WAV; --input plays a WAV
                                through the signal source first (--time all: as long as it is)
      response <file.cheeseboard> [--probe <net>] [--from 10] [--to 100k] [--vary <part>] [-o <out>]
                                a net's frequency response as CSV: gain in dB and phase (--vary: gains of a family)
      rest <file.cheeseboard>   the circuit at rest: the nets' voltages, the parts' currents and heat
      bom <file.cheeseboard> [-o <out>]
                                the bill of materials as CSV
      drc <file.cheeseboard> [--layout <name>]
                                the design rules check of each layout (or one); exit code 1 on errors
      layout <file.cheeseboard> [--kind perfboard|stripboard|breadboard|pcb] [--size <columns>x<rows>] [--layout <name>]
             [--time 30s] [--seed <n>] [--workers <n>] [--rounds <n>] [--moves <n>] [--wires] [-o <out.cheeseboard>]
                                auto layout: on a new board of the kind (default: a breadboard), or again on the layout
                                named; prints how tidy it is (--wires: each wire), -o saves the project with it (Ctrl+C stops the search)
      board <file.cheeseboard> [--layout <name>] [-o <out.svg>]
                                a layout's printable build sheet: both sides at 1:1 as SVG
      export <file.cheeseboard> --3d <out.glb|out.stl|out.3mf|out.step> [--layout <name>] [--detailed]
                                a layout's 3D model: the board and its parts, in millimetres
      gerber <file.cheeseboard> -o <out.zip> [--layout <name>]
                                a PCB layout's production files: Gerber X2 and Excellon drill, for any board house
      dsn <file.cheeseboard> -o <out.dsn> [--layout <name>]
                                a PCB layout as a Specctra design, for an outside autorouter such as Freerouting
      ses <file.cheeseboard> <routed.ses> -o <out.cheeseboard> [--layout <name>]
                                puts the tracks of the autorouter's session on the PCB layout
      import <file.asc|file.net> -o <out.cheeseboard>
                                an LTspice schematic or a KiCad netlist as a project
      parts <library file>...   the parts and footprints a KiCad (.kicad_sym, .kicad_mod) or SPICE (.lib) library holds
      script <file.csx> [<file.cheeseboard>] [-o <out.cheeseboard>]
                                runs a macro on a project (or an empty one); -o saves what it made of it
      part <file.csx>           checks a part's script and shows the part it makes
      --version                 the version

      --allow-scripts           with any command: lets parts programmed by scripts run in simulations. A script can do
                                anything you can: only for projects you trust
    """;

if (args.Contains("--allow-scripts"))
{
    args = [.. args.Where(a => a != "--allow-scripts")];
    ScriptHost.Install(_ => true);
}
else
{
    ScriptHost.Install(_ => false);
}

switch (args)
{
    case ["--version"]:
        Console.WriteLine(typeof(ProjectFile).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        return 0;
    case ["info", var path]:
        return Run(path, project =>
        {
            Console.WriteLine($"{project.Name}: {project.Schematic.Components.Length} components, {project.Library.Length} parts, {project.Schematic.Wires.Length} wires");
            foreach (var c in project.Schematic.Components)
            {
                Console.WriteLine($"  {c.Designator,-6} {c.Value,-12} {project.FindPart(c.PartId)?.Name}");
            }
        });
    case ["nets", var path]:
        return Run(path, project =>
        {
            var netlist = SchematicNetlist.Compute(project);
            string Pin(PinRef p) => $"{project.Schematic.Find(p.Component)?.Designator}-{p.Pin}";
            foreach (var net in netlist.Nets)
            {
                Console.WriteLine($"{net.Name}: {string.Join(' ', net.Pins.Select(Pin))}");
            }
            if (netlist.Unconnected.Length > 0) Console.WriteLine($"unconnected: {string.Join(' ', netlist.Unconnected.Select(Pin))}");
        });
    case ["check", var path]:
        {
            var errors = 0;
            var code = Run(path, project =>
            {
                var diagnostics = Erc.Check(project);
                foreach (var d in diagnostics) Console.WriteLine($"{d.Severity.ToString().ToLowerInvariant()} {d.Code}: {d.Message}");
                errors = diagnostics.Count(d => d.Severity == Severity.Error);
                var warnings = diagnostics.Count(d => d.Severity == Severity.Warning);
                Console.WriteLine(diagnostics.IsEmpty ? "No problems found" : $"{errors} errors, {warnings} warnings");
            });
            return code != 0 ? code : errors > 0 ? 1 : 0;
        }
    case ["netlist", var path, .. var options]:
        return Export(path, Option(options, "--format") ?? "spice", Option(options, "-o"), ["spice", "kicad"]);
    case ["simulate", var path, .. var options]:
        return Simulate(path, options);
    case ["listen", var path, .. var options]:
        return Listen(path, options);
    case ["response", var path, .. var options]:
        return Response(path, options);
    case ["rest", var path]:
        return Run(path, project =>
        {
            var rest = Analyses.AtRest(project);
            foreach (var warning in rest.Warnings) Console.Error.WriteLine($"warning: {warning}");
            foreach (var (net, volts) in rest.Nets) Console.WriteLine($"{net,-16} {ValueText.Format(volts, Unit.Volt)}");
            foreach (var p in rest.Parts) Console.WriteLine($"{p.Designator,-6} {p.Value,-10} {ValueText.Format(p.Volts, Unit.Volt),12} {ValueText.Format(p.Amps, Unit.Ampere),12} {ValueText.Format(p.Watts, Unit.Watt),12}");
        });
    case ["bom", var path, .. var options]:
        return Export(path, "bom", Option(options, "-o"), ["bom"]);
    case ["drc", var path, .. var options]:
        {
            var errors = 0;
            var code = Run(path, project =>
            {
                var layouts = Layouts(project, Option(options, "--layout"));
                foreach (var layout in layouts)
                {
                    var analysis = BoardAnalysis.Analyze(project, layout);
                    Console.WriteLine($"{layout.Name}: {analysis.Nets.Count(n => n.IsComplete)} of {analysis.Nets.Length} nets done, {analysis.Placed.Length} parts placed");
                    foreach (var d in analysis.Problems) Console.WriteLine($"  {d.Severity.ToString().ToLowerInvariant()} {d.Code}: {d.Message}");
                    errors += analysis.Problems.Count(d => d.Severity == Severity.Error);
                }
                if (layouts.Count == 0) Console.WriteLine("No layouts");
            });
            return code != 0 ? code : errors > 0 ? 1 : 0;
        }
    case ["layout", var path, .. var options]:
        return Run(path, project => AutoLayoutCommand(project, options));
    case ["board", var path, .. var options]:
        return Run(path, project =>
        {
            var layout = Layouts(project, Option(options, "--layout")).FirstOrDefault() ?? throw new ArgumentException("the project has no layout");
            var result = new BoardSheetExporter(layout.Id).Export(project);
            foreach (var warning in result.Warnings) Console.Error.WriteLine($"warning: {warning}");
            if (Option(options, "-o") is { } output) File.WriteAllText(output, result.Text);
            else Console.Write(result.Text);
        });
    case ["export", var path, .. var options] when Option(options, "--3d") is { } output:
        return Run(path, project =>
        {
            var exporter = ModelExporters.ForFile(output) ?? throw new ArgumentException($"unknown 3D format {Path.GetExtension(output)}: .glb, .stl, .3mf or .step");
            if (exporter is StepExporter && options.Contains("--detailed")) exporter = new StepExporter(detailed: true);
            var layout = Layouts(project, Option(options, "--layout")).FirstOrDefault() ?? throw new ArgumentException("the project has no layout");
            var scene = BoardModel.Build(project, layout);
            File.WriteAllBytes(output, exporter.Export(scene));
            Console.Error.WriteLine($"{layout.Name}: {scene.Meshes.Length} meshes, {scene.TriangleCount} triangles");
        });
    case ["gerber", var path, .. var options] when Option(options, "-o") is { } output:
        return Run(path, project =>
        {
            var layout = PcbLayout(project, options);
            foreach (var warning in GerberExport.Warnings(project, layout)) Console.Error.WriteLine($"warning: {warning}");
            File.WriteAllBytes(output, GerberExport.Zip(project, layout));
        });
    case ["dsn", var path, .. var options] when Option(options, "-o") is { } output:
        return Run(path, project => File.WriteAllText(output, Specctra.Design(project, PcbLayout(project, options))));
    case ["ses", var path, var session, .. var options] when Option(options, "-o") is { } output:
        try
        {
            return Run(path, project =>
            {
                var layout = PcbLayout(project, options);
                var wires = Specctra.ReadSession(File.ReadAllText(session), layout);
                var routed = LayoutEdits.ReplaceAutoWires(layout.Id, wires).Apply(project);
                ProjectFile.Save(routed, output, "cli");
                var analysis = BoardAnalysis.Analyze(routed, routed.FindLayout(layout.Id)!);
                Console.Error.WriteLine($"{layout.Name}: {analysis.Nets.Count(n => n.IsComplete)} of {analysis.Nets.Length} nets done");
            });
        }
        catch (FormatException e)
        {
            Console.Error.WriteLine($"{session}: {e.Message}");
            return 1;
        }
    case ["import", var source, .. var options] when Option(options, "-o") is { } output:
        try
        {
            var import = SchematicImports.Read(source);
            foreach (var warning in import.Warnings) Console.Error.WriteLine($"note: {warning}");
            ProjectFile.Save(import.Project, output, "cli");
            Console.Error.WriteLine($"{import.Project.Name}: {import.Project.Schematic.Components.Length} components, {SchematicNetlist.Compute(import.Project).Nets.Length} nets");
            return 0;
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"{source}: {e.Message}");
            return 1;
        }
    case ["parts", .. { Length: > 0 } files]:
        try
        {
            var import = PartImport.Read(files);
            foreach (var part in import.Parts) Console.WriteLine($"{part.ReferencePrefix,-4} {part.Name,-24} {part.Symbol.Pins.Length,3} pins  {(part.Spice is { } s ? s.Model is null ? s.Kind.ToString() : $"{s.Kind}, with its model" : "not simulated")}");
            foreach (var id in import.Footprints) Console.WriteLine($"     {Footprints.Find(id)?.Name}: footprint, {Footprints.Find(id)?.Pads.Length} leads");
            foreach (var note in import.Notes) Console.Error.WriteLine($"note: {note}");
            return import.Parts.IsEmpty && import.Footprints.IsEmpty ? 1 : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    case ["script", var script, .. var rest]:
        try
        {
            var input = rest is [var first, ..] && first != "-o" ? first : null;
            var project = input is null ? Project.Empty : ProjectFile.Load(input);
            using var stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                stop.Cancel();
            };
            var made = ScriptHost.RunMacro(File.ReadAllText(script), project, print: Console.WriteLine, cancel: stop.Token);
            if (Option(rest, "-o") is { } target) ProjectFile.Save(made, target, "cli");
            return 0;
        }
        catch (Exception e) when (e is ScriptException or ProjectFileException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Console.Error.WriteLine($"{script}: {e.Message}");
            return 1;
        }
    case ["part", var script]:
        try
        {
            var part = ScriptHost.MakePart(File.ReadAllText(script));
            Console.WriteLine($"{part.Name} ({part.ReferencePrefix}): {part.Symbol.Pins.Length} pins, {(part.Spice is { } s ? s.Kind.ToString() : "not simulated")}, footprint {part.Footprint ?? "by its pins"}");
            foreach (var pin in part.Symbol.Pins) Console.WriteLine($"  {pin.Number,-4} {pin.Name,-10} {pin.Type}");
            return 0;
        }
        catch (Exception e) when (e is ScriptException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"{script}: {e.Message}");
            return 1;
        }
    default:
        Console.Error.WriteLine(Usage);
        return 2;
}

// The layout asked for, or the first PCB.
Layout PcbLayout(Project project, string[] options)
{
    var layouts = Layouts(project, Option(options, "--layout"));
    return layouts.FirstOrDefault(l => l.Kind == LayoutKind.Pcb) ?? throw new ArgumentException(layouts.Count > 0 && Option(options, "--layout") is { } name ? $"{name} is not a PCB" : "the project has no PCB layout");
}

// Auto layout on a new board or an existing layout, with its result in numbers.
void AutoLayoutCommand(Project project, string[] options)
{
    int Number(string name, int fallback) => Option(options, name) is not { } text ? fallback
        : int.TryParse(text, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : throw new ArgumentException($"{name} {text} is not a whole number");
    var time = Option(options, "--time") is not { } t ? 30
        : ValueText.TryParse(t, Unit.Second, out var s) && s > 0 ? s : throw new ArgumentException($"--time {t} is not a time (like 30s or 5m)");
    Layout layout;
    if (Option(options, "--layout") is { } name)
    {
        layout = Layouts(project, name)[0];
    }
    else
    {
        var kindText = Option(options, "--kind") ?? "breadboard";
        if (!Enum.TryParse<LayoutKind>(kindText, ignoreCase: true, out var kind)) throw new ArgumentException($"--kind {kindText}: perfboard, stripboard, breadboard or pcb");
        BoardSpec? board = null;
        if (Option(options, "--size") is { } size)
        {
            var parts = size.Split('x');
            board = parts.Length == 2 && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var c) && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var r) && c > 0 && r > 0
                ? new(c, kind == LayoutKind.Breadboard ? Breadboard.Rows : r)
                : throw new ArgumentException($"--size {size} is not a size (like 63x18)");
        }
        layout = Layout.Create($"Auto {kind.ToString().ToLowerInvariant()}", board, kind);
        project = project.WithLayout(layout);
    }

    var defaults = new AutoLayoutOptions();
    var settings = new AutoLayoutOptions
    {
        TimeLimit = TimeSpan.FromSeconds(time),
        Seed = Number("--seed", defaults.Seed),
        Workers = Number("--workers", 0),
        MaxRounds = Number("--rounds", 0) is > 0 and var rounds ? rounds : int.MaxValue,
        MovesPerRound = Number("--moves", 0),
    };
    using var stop = new CancellationTokenSource();
    ConsoleCancelEventHandler cancel = (_, e) =>
    {
        e.Cancel = true;
        stop.Cancel();
    };
    Console.CancelKeyPress += cancel;
    try
    {
        var result = AutoLayout.Run(project, layout.Id, settings, cancellationToken: stop.Token);
        project = project.WithLayout(result.Layout);
        Console.WriteLine($"{layout.Name} ({result.Layout.Board.Columns}x{result.Layout.Board.Rows}): {result.Rounds} rounds in {result.Elapsed.TotalSeconds:0.0} s");
        Console.WriteLine($"  score   {result.InitialScore.Total:0} -> {result.Score.Total:0}: {result.Score}");
        Console.WriteLine($"  quality {LayoutQuality.Measure(project, result.Layout)}");
        if (options.Contains("--wires"))
        {
            var analysis = BoardAnalysis.Analyze(project, result.Layout);
            foreach (var wire in result.Layout.Wires.OfType<Jumper>().OrderByDescending(j => j.Length))
            {
                var net = analysis.NetsAt(wire.A).FirstOrDefault() ?? analysis.NetsAt(wire.B).FirstOrDefault() ?? "?";
                var under = analysis.Placed.Where(p => p.Bodies.Any(b => LayoutQuality.Crosses(wire, b))).Select(p => p.Component.Designator).ToList();
                Console.WriteLine($"    {result.Layout.HoleLabel(wire.A),-4} {result.Layout.HoleLabel(wire.B),-4} {wire.Length,5:0.0} {net}{(under.Count > 0 ? "  over " + string.Join(", ", under) : "")}");
            }
        }
        if (Option(options, "-o") is { } output) ProjectFile.Save(project, output, "cli");
    }
    finally
    {
        Console.CancelKeyPress -= cancel;
    }
}

// Runs a transient and writes CSV: time, then one column per probed net.
int Simulate(string path, string[] options)
{
    double Seconds(string name, double fallback)
    {
        var text = Option(options, name);
        if (text is null) return fallback;
        return ValueText.TryParse(text, Unit.Second, out var v) && v > 0 ? v : throw new ArgumentException($"{name} {text} is not a time (like 50ms)");
    }
    try
    {
        var (time, interval, step) = (Seconds("--time", 50e-3), Seconds("--interval", 0), Seconds("--step", 10e-6));
        if (interval == 0) interval = time / 1000;
        var probes = options.Select((o, i) => (o, i)).Where(x => x.o == "--probe" && x.i + 1 < options.Length).Select(x => options[x.i + 1]).ToList();
        return Run(path, project =>
        {
            var nets = SchematicNetlist.Compute(project).Nets;
            if (probes.Count == 0) probes = [.. nets.Where(n => n.IsNamed && n.Name != "GND").Select(n => n.Name)];
            var unknown = probes.Where(p => nets.All(n => n.Name != p)).ToList();
            if (unknown.Count > 0) throw new ArgumentException($"no net called {string.Join(", ", unknown)}; the nets are {string.Join(", ", nets.Select(n => n.Name))}");
            using var sim = CircuitSimulation.Start(project, new SimulationSettings(Math.Min(step, interval), options.Contains("--power-on")));
            foreach (var warning in sim.Warnings) Console.Error.WriteLine($"warning: {warning}");
            using var writer = Option(options, "-o") is { } output ? new StreamWriter(output) : new StreamWriter(Console.OpenStandardOutput());
            writer.Write("time");
            foreach (var probe in probes) writer.Write("," + BomExporter.Csv(probe));
            writer.Write('\n');
            var count = (int)Math.Round(time / interval);
            for (var i = 0; i <= count; ++i)
            {
                sim.AdvanceTo(i * interval);
                writer.Write((i * interval).ToString("G10", CultureInfo.InvariantCulture));
                foreach (var probe in probes) writer.Write("," + sim.Voltage(probe).ToString("G6", CultureInfo.InvariantCulture));
                writer.Write('\n');
            }
        });
    }
    catch (Exception e) when (e is ArgumentException or SimulationException)
    {
        Console.Error.WriteLine(e.Message);
        return e is ArgumentException ? 2 : 1;
    }
}

// A net's frequency response as CSV.
int Response(string path, string[] options) => Run(path, project =>
{
    double Hertz(string name, double fallback)
    {
        if (Option(options, name) is not { } text) return fallback;
        return ValueText.TryParse(text, Unit.None, out var v) && v > 0 ? v : throw new ArgumentException($"{name} {text} is not a frequency (like 20k)");
    }
    var (from, to) = (Hertz("--from", 10), Hertz("--to", 100e3));
    var net = Option(options, "--probe") ?? AudioRenderer.DefaultNet(AudioRenderer.Nets(project)) ?? throw new ArgumentException("the schematic has no nets");
    var source = Analyses.Sources(project).FirstOrDefault() ?? throw new ArgumentException("the schematic has no signal source");
    var family = Option(options, "--vary") is not { } vary ? [new Variation("", project)]
        : Analyses.Vary(project, (project.Schematic.FindByDesignator(vary) ?? throw new ArgumentException($"no part called {vary}")).Id);
    var curves = family.Select(v => Analyses.Response(v.Project, source.Id, net, from, to, label: v.Label)).ToList();
    using var writer = Option(options, "-o") is { } output ? new StreamWriter(output) : new StreamWriter(Console.OpenStandardOutput());
    writer.Write(curves.Count == 1 ? "frequency,gain (dB),phase (deg)\n" : $"frequency,{string.Join(',', curves.Select(c => BomExporter.Csv(c.Label)))}\n");
    var phases = curves[0].Phases();
    for (var i = 0; i < curves[0].Frequencies.Length; ++i)
    {
        string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        writer.Write($"{F(curves[0].Frequencies[i])},{string.Join(',', curves.Select(c => F(c.Decibels(i))))}{(curves.Count == 1 ? "," + F(phases[i]) : "")}\n");
    }
});

// Renders a net as sound into a WAV.
int Listen(string path, string[] options)
{
    try
    {
        return Run(path, project =>
        {
            var output = Option(options, "-o") ?? throw new ArgumentException("listen needs an output file: -o <out.wav>");
            var text = Option(options, "--time") ?? "3s";
            AudioInput? input = null;
            if (Option(options, "--input") is { } file)
            {
                input = new((Analyses.Sources(project).FirstOrDefault() ?? throw new ArgumentException("the schematic has no signal source to play through")).Id, AudioClip.LoadWav(file));
                if (text == "all") text = Math.Min(input.Clip.Seconds, 600).ToString("R", CultureInfo.InvariantCulture) + "s";
            }
            if (!ValueText.TryParse(text, Unit.Second, out var seconds) || seconds is not (> 0 and <= 600)) throw new ArgumentException($"--time {text} is not a time up to 600s (like 3s)");
            var nets = AudioRenderer.Nets(project);
            var net = Option(options, "--probe") ?? AudioRenderer.DefaultNet(nets) ?? throw new ArgumentException("the schematic has no nets");
            if (!nets.Contains(net)) throw new ArgumentException($"no net called {net}; the nets are {string.Join(", ", nets)}");
            var render = AudioRenderer.Render(project, net, seconds, input: input);
            foreach (var warning in render.Warnings) Console.Error.WriteLine($"warning: {warning}");
            if (render.Clip.IsSilent) Console.Error.WriteLine($"warning: {net} is silent");
            render.Clip.SaveWav(output);
            Console.Error.WriteLine($"{net}: {ValueText.Format(render.Clip.Seconds, Unit.Second)}, peak {ValueText.Format(render.Clip.Peak, Unit.Volt)}");
        });
    }
    catch (SimulationException e)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

// The project's layouts, or the one named (case ignored).
static List<Layout> Layouts(Project project, string? name)
{
    if (name is null) return [.. project.Layouts];
    return project.Layouts.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) is { } layout
        ? [layout]
        : throw new ArgumentException($"no layout called {name}; the layouts are {string.Join(", ", project.Layouts.Select(l => l.Name))}");
}

static string? Option(string[] options, string name)
{
    var i = Array.IndexOf(options, name);
    return i >= 0 && i + 1 < options.Length ? options[i + 1] : null;
}

// Writes the export to the output file (or standard output); warnings go to standard error.
static int Export(string path, string format, string? output, string[] formats)
{
    if (!formats.Contains(format, StringComparer.OrdinalIgnoreCase) || Exporters.Find(format) is not { } exporter)
    {
        Console.Error.WriteLine($"unknown format {format}: {string.Join(" or ", formats)}");
        return 2;
    }
    return Run(path, project =>
    {
        var result = exporter.Export(project);
        foreach (var warning in result.Warnings) Console.Error.WriteLine($"warning: {warning}");
        if (output is null) Console.Write(result.Text);
        else File.WriteAllText(output, result.Text);
    });
}

static int Run(string path, Action<Project> action)
{
    try
    {
        action(ProjectFile.Load(path));
        return 0;
    }
    catch (Exception e) when (e is ProjectFileException or IOException or UnauthorizedAccessException or InvalidDataException or SimulationException)
    {
        Console.Error.WriteLine($"{path}: {e.Message}");
        return 1;
    }
    catch (ArgumentException e)
    {
        Console.Error.WriteLine(e.Message);
        return 2;
    }
}
