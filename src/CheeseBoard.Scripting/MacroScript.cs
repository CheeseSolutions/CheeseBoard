using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using CheeseBoard.Formats;
using CheeseBoard.Simulation;

namespace CheeseBoard.Scripting;

/// <summary>A component of the schematic, as a macro sees it. Setting something changes the document the macro works on.</summary>
public sealed class ScriptComponent
{
    private readonly MacroScript _macro;

    internal ScriptComponent(MacroScript macro, ComponentId id) => (_macro, Id) = (macro, id);

    internal ComponentId Id { get; }

    private SchematicComponent Data => _macro.Project.Schematic.Find(Id) ?? throw new InvalidOperationException("this part was deleted");

    /// <summary>Its designator, such as <c>R1</c>.</summary>
    public string Name
    {
        get => Data.Designator;
        set => _macro.Apply(SchematicEdits.SetDesignator(Id, value));
    }

    /// <summary>Its value as written, such as <c>4k7</c>.</summary>
    public string Value
    {
        get => Data.Value;
        set => _macro.Apply(SchematicEdits.SetValue(Id, value));
    }

    /// <summary>Its value as a number in ohms, farads, henries or volts; NaN if it has none.</summary>
    public double Number
    {
        get => ValueText.TryParse(Data.Value, _macro.Project.PartOf(Data).ValueUnit, out var v) ? v : double.NaN;
        set => Value = ValueText.Format(value, _macro.Project.PartOf(Data).ValueUnit);
    }

    /// <summary>What kind of part it is, such as <c>Resistor</c>.</summary>
    public string Part => _macro.Project.PartOf(Data).Name;

    /// <summary>Where it is, in dots to the right.</summary>
    public double X => Data.Placement.Offset.X / (double)SymbolBuilder.U;

    /// <summary>Where it is, in dots down.</summary>
    public double Y => Data.Placement.Offset.Y / (double)SymbolBuilder.U;

    /// <summary>The numbers of its pins.</summary>
    public IReadOnlyList<string> Pins => [.. _macro.Project.PartOf(Data).Symbol.Pins.Select(p => p.Number)];

    /// <summary>The net a pin (its number or name) is on; null if it is on none.</summary>
    public string? Net(string pin) => _macro.Netlist.NetOf(_macro.PinOf(Data, pin))?.Name;

    /// <summary>A property, such as <c>footprint</c> or a pot's <c>position</c>; null if it is not set.</summary>
    public string? this[string property]
    {
        get => Data.Properties.GetValueOrDefault(property);
        set => _macro.Apply(SchematicEdits.SetProperty(Id, property, value ?? ""));
    }

    /// <summary>Moves it by dots; wires at its pins stay where they are.</summary>
    public void Move(double right, double down) => _macro.Apply(SchematicEdits.Move(Selection.Of(Id), MacroScript.At(right, down)));

    /// <summary>Turns it by 90°.</summary>
    public void Rotate() => _macro.Apply(SchematicEdits.Rotate(ImmutableHashSet.Create(Id)));

    /// <summary>Deletes it.</summary>
    public void Delete() => _macro.Apply(SchematicEdits.Delete(Selection.Of(Id)));

    /// <inheritdoc/>
    public override string ToString() => $"{Name} {Value}";
}

/// <summary>A net's voltage over time.</summary>
public sealed class Recording
{
    internal Recording(string net, double[] times, double[] volts) => (Net, Times, Volts) = (net, times, volts);

    public string Net { get; }

    /// <summary>The times in seconds.</summary>
    public IReadOnlyList<double> Times { get; }

    /// <summary>The voltages at those times.</summary>
    public IReadOnlyList<double> Volts { get; }

    public double Min => Volts.Min();

    public double Max => Volts.Max();

    public double Average => Volts.Average();

    public double PeakToPeak => Max - Min;
}

/// <summary>
/// What a macro can use: the open document's parts and nets, drawing, simulating, layouts. All it changes is one undo
/// step. Places are in the dots of the schematic, y going down.
/// </summary>
public sealed class MacroScript
{
    private readonly Action<string> _print;
    private readonly CancellationToken _cancel;
    private readonly Selection _selection;
    private Netlist? _netlist;
    private Point? _row;

    internal MacroScript(Project project, Selection selection, Action<string> print, CancellationToken cancel) =>
        (Project, _selection, _print, _cancel) = (project, selection, print, cancel);

    /// <summary>The document as it is now, for what this API lacks (<c>CheeseBoard.Core</c>).</summary>
    public Project Project { get; private set; }

    internal Netlist Netlist => _netlist ??= SchematicNetlist.Compute(Project);

    /// <summary>Applies any edit of <c>CheeseBoard.Core</c>.</summary>
    public void Apply(Edit edit)
    {
        Project = edit.Apply(Project);
        _netlist = null;
    }

    /// <summary>Writes a line to the output.</summary>
    public void Print(object? value = null) => _print(value switch
    {
        null => "",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    });

    /// <summary>A number with its unit's prefix: <c>Text(4700, "Ohm")</c> is 4.7 kΩ.</summary>
    public static string Text(double value, string unit = "None") =>
        ValueText.Format(value, Enum.TryParse<Unit>(unit, ignoreCase: true, out var u) ? u : throw new ArgumentException($"there is no unit {unit}; there are {string.Join(", ", Enum.GetNames<Unit>())}"));

    /// <summary>Every part of the schematic.</summary>
    public IReadOnlyList<ScriptComponent> Parts => [.. Project.Schematic.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance).Select(c => new ScriptComponent(this, c.Id))];

    /// <summary>The selected parts.</summary>
    public IReadOnlyList<ScriptComponent> Selected => [.. Parts.Where(p => _selection.Contains(p.Id))];

    /// <summary>The names of the nets.</summary>
    public IReadOnlyList<string> Nets => [.. Netlist.Nets.Select(n => n.Name)];

    /// <summary>The part with a designator.</summary>
    public ScriptComponent Find(string name) =>
        Project.Schematic.FindByDesignator(name) is { } c ? new(this, c.Id) : throw new ArgumentException($"there is no part {name}");

    /// <summary>What can be given to <c>Add</c>: the built-in parts and those of the document.</summary>
    public IReadOnlyList<string> Library => [.. BuiltInParts.All.Concat(Project.Library).Select(p => p.Name).Distinct()];

    /// <summary>Adds a part by its name in the parts list (<c>Resistor</c>) and numbers it.</summary>
    /// <param name="part">Its name, or the end of its id.</param>
    /// <param name="value">Its value, or null for the part's default.</param>
    /// <param name="x">Where, in dots to the right; left out, it goes below the drawing, clear of it.</param>
    /// <param name="y">Where, in dots down.</param>
    /// <param name="turns">Quarter turns.</param>
    public ScriptComponent Add(string part, string? value = null, double? x = null, double? y = null, int turns = 0)
    {
        var all = Project.Library.Concat(BuiltInParts.All).ToList();
        var found = all.FirstOrDefault(p => p.Name.Equals(part, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(p => p.Id.EndsWith(":" + part, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"there is no part called {part}; Library lists them");
        return Add(found, value, x, y, turns);
    }

    private ScriptComponent Add(Part part, string? value, double? x, double? y, int turns)
    {
        var id = ComponentId.New();
        var at = x is null && y is null ? FreeSpot(part) : At(x ?? 0, y ?? 0);
        Apply(SchematicEdits.AddComponent(part, new Transform(at, (Rotation)(((turns % 4) + 4) % 4)), id));
        Apply(SchematicEdits.Annotate());
        if (value is not null) Apply(SchematicEdits.SetValue(id, value));
        return new(this, id);
    }

    // Parts added one after another stand in a row under all that was there before.
    private Point FreeSpot(Part part)
    {
        const long gap = 4 * SymbolBuilder.U;
        var size = part.Symbol.Pins.Aggregate(part.Symbol.Body, (r, p) => r.Include(p.Position)).Inflate(gap);
        if (_row is null)
        {
            var s = Project.Schematic;
            Rect[] drawn =
            [
                .. s.Components.Select(c => SchematicGeometry.Bounds(Project, c)),
                .. s.Wires.Select(w => Rect.FromCorners(w.A, w.B)),
                .. s.Labels.Select(l => new Rect(l.Position, l.Position)),
                .. s.Ports.Select(p => new Rect(p.Position, p.Position)),
            ];
            _row = drawn.Length == 0 ? Point.Zero : new Point(drawn.Min(r => r.Min.X), drawn.Max(r => r.Max.Y) + gap);
        }
        var at = (_row.Value - size.Min).Snap(Units.SchematicGrid);
        _row = _row.Value with { X = _row.Value.X + size.Width };
        return at;
    }

    /// <summary>Draws a wire.</summary>
    public void Wire(double x1, double y1, double x2, double y2) => Apply(SchematicEdits.AddWire(At(x1, y1), At(x2, y2), ElementId.New()));

    /// <summary>Puts a net's name at a point: the points of one name are one net.</summary>
    public void Label(string net, double x, double y) => Apply(SchematicEdits.AddLabel(net, At(x, y), Rotation.R0, ElementId.New()));

    /// <summary>Puts a ground at a point.</summary>
    public void Ground(double x, double y) => Apply(SchematicEdits.AddPort("GND", At(x, y), PowerStyle.Ground, ElementId.New()));

    /// <summary>Puts a supply at a point, such as <c>+9V</c>.</summary>
    public void Supply(string net, double x, double y) => Apply(SchematicEdits.AddPort(net, At(x, y), PowerStyle.Rail, ElementId.New()));

    /// <summary>
    /// Connects pins to a net by its name: <c>Connect("OUT", "R1.2", "Q1.C")</c>. <see cref="Redraw"/> then makes a tidy
    /// drawing of it, so a whole circuit can be written without places.
    /// </summary>
    public void Connect(string net, params string[] pins)
    {
        foreach (var text in pins)
        {
            if (text.Split('.', 2) is not [var name, var pin]) throw new ArgumentException($"\"{text}\" is no pin: write R1.2 or Q1.B");
            var component = Project.Schematic.FindByDesignator(name) ?? throw new ArgumentException($"there is no part {name}");
            var at = SchematicGeometry.PinEnds(Project, component).First(e => e.Pin == PinOf(component, pin).Pin).At;
            Apply(SchematicEdits.AddLabel(net, at, Rotation.R0, ElementId.New()));
        }
    }

    /// <summary>Draws the whole schematic anew from its connections.</summary>
    public void Redraw()
    {
        Apply(SchematicDrafter.Redraw());
        _row = null;
    }

    /// <summary>The problems the electrical rules check finds.</summary>
    public IReadOnlyList<string> Check() => [.. Erc.Check(Project).Select(d => $"{d.Severity}: {d.Message}")];

    /// <summary>Every net's voltage with no signal.</summary>
    public IReadOnlyDictionary<string, double> AtRest() => Analyses.AtRest(Project).Nets.ToDictionary(n => n.Net, n => n.Volts);

    /// <summary>Runs the circuit and records a net.</summary>
    /// <param name="net">The net's name.</param>
    /// <param name="seconds">How long to record.</param>
    /// <param name="settle">How long to run before that.</param>
    /// <param name="samples">How many voltages to record.</param>
    public Recording Record(string net, double seconds = 0.02, double settle = 0.2, int samples = 1000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 2);
        using var sim = CircuitSimulation.Start(Project, new SimulationSettings(Math.Min(10e-6, seconds / samples), PowerOn: true));
        if (double.IsNaN(sim.Voltage(net))) throw new ArgumentException($"there is no net {net} in the simulation; Nets lists them");
        var (times, volts) = (new double[samples], new double[samples]);
        for (var i = 0; i < samples; ++i)
        {
            var time = settle + (seconds * i / (samples - 1));
            while (sim.Time < time)
            {
                _cancel.ThrowIfCancellationRequested();
                if (!sim.Step()) throw new InvalidOperationException("the simulation ended early");
            }
            (times[i], volts[i]) = (time - settle, sim.Voltage(net));
        }
        return new(net, times, volts);
    }

    /// <summary>The gain in decibels from a signal source (the first, if none is named) to a net, at a frequency in hertz.</summary>
    public double Gain(string net, double frequency, string? source = null)
    {
        var from = source is not null ? Find(source).Id
            : Project.Schematic.Components.FirstOrDefault(c => Project.SpiceOf(c)?.Kind == SpiceKind.SignalSource)?.Id ?? throw new InvalidOperationException("the circuit has no signal source");
        var curve = Analyses.Response(Project, from, net, frequency, frequency * 1.01, 1, cancel: _cancel);
        return curve.Decibels(0);
    }

    /// <summary>The names of the board layouts.</summary>
    public IReadOnlyList<string> Boards => [.. Project.Layouts.Select(l => l.Name)];

    /// <summary>Adds an empty perfboard.</summary>
    public void AddBoard(string name, int columns = 30, int rows = 20) => Apply(LayoutEdits.AddLayout(Layout.Create(name, new(columns, rows))));

    /// <summary>Adds an empty stripboard: strips along the rows.</summary>
    public void AddStripboard(string name, int columns = 37, int rows = 24) =>
        Apply(LayoutEdits.AddLayout(Layout.Create(name, new(columns, rows), LayoutKind.Stripboard)));

    /// <summary>Adds an empty breadboard: 63 columns is a full-size one, 30 a half.</summary>
    public void AddBreadboard(string name, int columns = 63) =>
        Apply(LayoutEdits.AddLayout(Layout.Create(name, new(columns, Breadboard.Rows), LayoutKind.Breadboard)));

    /// <summary>Adds an empty PCB: one or two copper layers, and the net that fills what is left of the bottom one.</summary>
    public void AddPcb(string name, int columns = 40, int rows = 30, int layers = 2, string? fill = null) =>
        Apply(LayoutEdits.AddLayout(Layout.Create(name, new(columns, rows), LayoutKind.Pcb) with { Pcb = new() { Layers = layers is 1 or 2 ? layers : throw new ArgumentException("A PCB has 1 or 2 copper layers"), BottomPour = fill } }));

    /// <summary>Puts a part on a board: the hole of its first lead, counted from 1 at the top left, and quarter turns.</summary>
    public void Place(string board, string part, int column, int row, int turns = 0) =>
        Apply(LayoutEdits.Place(Board(board).Id, Find(part).Id, new(new(column - 1, row - 1), (Rotation)(((turns % 4) + 4) % 4))));

    /// <summary>Places the parts still in the tray where they fit, and wires the board. Returns how many nets are not done.</summary>
    public int Autoroute(string board)
    {
        var id = Board(board).Id;
        Apply(LayoutEdits.SetPlacements(id, QuickPlacer.Place(Project, id)));
        Apply(LayoutEdits.ReplaceAutoWires(id, Autorouter.Route(Project, id, cancellationToken: _cancel).Wires));
        return BoardAnalysis.Analyze(Project, Board(board)).Nets.Count(n => !n.IsComplete);
    }

    private Layout Board(string name) => Project.Layouts.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"there is no board {name}");

    /// <summary>The circuit as text: <c>spice</c>, <c>kicad</c> (netlists) or <c>bom</c> (the parts list as CSV).</summary>
    public string Export(string format) => format.ToLowerInvariant() switch
    {
        "spice" => new SpiceNetlistExporter().Export(Project).Text,
        "kicad" => KiCadNetlist.Write(Project),
        "bom" => new BomExporter().Export(Project).Text,
        _ => throw new ArgumentException($"there is no format {format}: spice, kicad or bom"),
    };

    internal PinRef PinOf(SchematicComponent component, string pin)
    {
        var pins = Project.PartOf(component).Symbol.Pins;
        var found = pins.FirstOrDefault(p => p.Name.Equals(pin, StringComparison.OrdinalIgnoreCase)) ?? pins.FirstOrDefault(p => p.Number == pin)
            ?? throw new ArgumentException($"{component.Designator} has no pin {pin}; it has {string.Join(", ", pins.Select(p => p.Name == p.Number ? p.Number : $"{p.Number} ({p.Name})"))}");
        return new(component.Id, found.Number);
    }

    internal static Point At(double x, double y) => SymbolBuilder.P(x, y).Snap(Units.SchematicGrid);
}
