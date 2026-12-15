using System.Collections.Immutable;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Scripting;

/// <summary>The side of a box symbol a pin is on.</summary>
public enum Side
{
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>The pins of a programmed part during a step of the simulation: <c>p["IN"]</c> reads a voltage, <c>p["OUT"] = 5</c> drives one.</summary>
public sealed class Pins
{
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool[] _drives;
    private readonly double[] _in;

    internal Pins(Part part)
    {
        var pins = part.Symbol.Pins;
        for (var i = 0; i < pins.Length; ++i)
        {
            _index.TryAdd(pins[i].Name, i);
        }
        for (var i = 0; i < pins.Length; ++i) _index.TryAdd(pins[i].Number, i);
        _drives = [.. pins.Select(p => p.Type == PinType.Output)];
        (_in, Outputs) = (new double[pins.Length], new double[pins.Length]);
    }

    internal double[] Outputs { get; }

    /// <summary>The simulated time in seconds.</summary>
    public double Time { get; private set; }

    /// <summary>The time since the last step in seconds; it varies, and is 0 at the first.</summary>
    public double Delta { get; private set; }

    /// <summary>The voltage of a pin to ground, by its name or number. Only a pin of type Output can be set.</summary>
    public double this[string pin]
    {
        get => _in[Find(pin)];
        set
        {
            var i = Find(pin);
            if (!_drives[i]) throw new ArgumentException($"{pin} is not an output: give the pin the type Output to drive it");
            Outputs[i] = value;
        }
    }

    private int Find(string pin) => _index.TryGetValue(pin, out var i) ? i : throw new ArgumentException($"the part has no pin {pin}; it has {string.Join(", ", _index.Keys)}");

    internal void Begin(double time, ReadOnlySpan<double> inputs)
    {
        (Delta, Time) = (Math.Max(0, time - Time), time);
        inputs.CopyTo(_in);
    }
}

/// <summary>
/// What a part's script can use. It draws the symbol in units of the dots on the schematic (y goes down), says which
/// footprint the part has, and how it is simulated: as a SPICE model (<see cref="Spice"/>) or programmed (<see cref="Step"/>).
/// </summary>
public sealed class PartScript
{
    private readonly string? _instanceValue;
    private readonly SymbolBuilder _symbol = new();
    private readonly List<BuiltInParts.BoxPin> _box = [];
    private readonly List<(string Name, GridPoint Hole)> _pads = [];
    private string _name = "", _prefix = "U", _value = "", _category = "My parts", _description = "";
    private (double X1, double Y1, double X2, double Y2)? _body;
    private (Rect2 Body, double Height)? _footprintBody;
    private string? _footprint, _spice;
    private int _drawnPins;
    private readonly List<string> _order = [];
    private bool _drawn;

    internal PartScript(string? instanceValue) => _instanceValue = instanceValue;

    internal Action<Pins>? OnStep { get; private set; }

    /// <summary>The resistance outputs drive through, in ohms.</summary>
    public double OutputOhms { get; set; } = 100;

    /// <summary>The value of the component being simulated, such as <c>2Hz</c>; while the part is drawn, its default.</summary>
    public string Value => _instanceValue ?? _value;

    /// <summary>The number in <see cref="Value"/>, with its prefix (<c>4k7</c>, <c>2Hz</c>, <c>300ms</c>), or a fallback.</summary>
    public double Number(double fallback)
    {
        foreach (var unit in Enum.GetValues<Unit>())
        {
            if (ValueText.TryParse(Value, unit, out var v)) return v;
        }
        return fallback;
    }

    /// <summary>Names the part. Call it first.</summary>
    /// <param name="name">Its name in the parts list.</param>
    /// <param name="prefix">What its designators start with.</param>
    /// <param name="value">The value a new one gets.</param>
    /// <param name="category">Where it is listed.</param>
    /// <param name="description">A line about it.</param>
    public void Part(string name, string prefix = "U", string value = "", string category = "My parts", string description = "") =>
        (_name, _prefix, _value, _category, _description) = (name.Trim(), prefix.Trim(), value, category, description);

    /// <summary>Adds a pin to a box symbol, on a side of it, in order from the top or left.</summary>
    public void Pin(string number, string name, Side side, PinType type = PinType.Passive)
    {
        _box.Add(new(number, name, (BuiltInParts.Side)side, type));
        _order.Add(number);
    }

    /// <summary>Adds a pin to a drawn symbol: its end at a point (a whole or half dot), its line going towards the body.</summary>
    /// <param name="number">Its number, as on the footprint.</param>
    /// <param name="name">Its name.</param>
    /// <param name="x">Where wires connect.</param>
    /// <param name="y">Where wires connect.</param>
    /// <param name="side">The side of the body it is on.</param>
    /// <param name="length">How long its line is.</param>
    /// <param name="type">What it does.</param>
    public void Pin(string number, string name, double x, double y, Side side, double length = 1, PinType type = PinType.Passive)
    {
        var (dx, dy) = side switch
        {
            Side.Left => (1, 0),
            Side.Right => (-1, 0),
            Side.Top => (0, 1),
            _ => (0, -1),
        };
        _symbol.Pin(number, name, x, y, dx, dy, length, type);
        ++_drawnPins;
        _order.Add(number);
    }

    /// <summary>Draws a line on the symbol.</summary>
    public void Line(double x1, double y1, double x2, double y2, double width = 0) => Drawn(_symbol.Line(x1, y1, x2, y2, width));

    /// <summary>Draws a rectangle.</summary>
    public void Rect(double x1, double y1, double x2, double y2, bool filled = false) => Drawn(_symbol.Rect(x1, y1, x2, y2, filled ? Fill.Solid : Fill.None));

    /// <summary>Draws a circle.</summary>
    public void Circle(double x, double y, double radius, bool filled = false) => Drawn(_symbol.Circle(x, y, radius, filled ? Fill.Solid : Fill.None));

    /// <summary>Draws an arc.</summary>
    public void Arc(double x, double y, double radius, double startDegrees, double sweepDegrees) => Drawn(_symbol.Arc(x, y, radius, startDegrees, sweepDegrees));

    /// <summary>Draws a closed shape through points.</summary>
    public void Polygon(bool filled, params (double X, double Y)[] points) => Drawn(_symbol.Polygon(filled ? Fill.Solid : Fill.None, points));

    /// <summary>Draws a line through points.</summary>
    public void Polyline(params (double X, double Y)[] points) => Drawn(_symbol.Polyline(Fill.None, points));

    /// <summary>Writes on the symbol, centred at a point.</summary>
    public void Text(double x, double y, string text, double size = 0.6) => Drawn(_symbol.Text(x, y, text, size));

    /// <summary>The body of a drawn symbol, without its pins: where it is clicked, and where its name is written beside.</summary>
    public void Body(double x1, double y1, double x2, double y2) => _body = (x1, y1, x2, y2);

    private void Drawn(SymbolBuilder _) => _drawn = true;

    /// <summary>The footprint by its id, such as <c>dip-8-w3</c>.</summary>
    public void Footprint(string id) => _footprint = Footprints.Find(id) is not null ? id : throw new ArgumentException($"there is no footprint {id}");

    /// <summary>A footprint of your own, a lead at a time: the pin's number or name, and its hole (right, down).</summary>
    public void Pad(string pin, int column, int row) => _pads.Add((pin, new(column, row)));

    /// <summary>The outline of your own footprint from above, in holes, and its height in millimetres.</summary>
    public void FootprintBody(double x1, double y1, double x2, double y2, double heightMm = 5) => _footprintBody = (Rect2.FromPoints(new(x1, y1), new(x2, y2)), heightMm);

    /// <summary>A SPICE <c>.subckt</c> to simulate the part with; its nodes are the pins in the order they were added.</summary>
    public void Spice(string subcircuit) => _spice = subcircuit;

    /// <summary>
    /// Programs the part: called after every step of the simulator (10 µs or less) with its pins. Variables of the script
    /// keep their values from step to step, and every component has its own.
    /// </summary>
    public void Step(Action<Pins> step) => OnStep = step;

    internal Part Build(string code)
    {
        if (_name.Length == 0) throw new ScriptException("the script names no part: start with Part(\"My part\")");
        if (_box.Count > 0 && (_drawnPins > 0 || _drawn)) throw new ScriptException("a symbol is either a box (pins on sides) or drawn (pins at points), not both");
        if (_box.Count + _drawnPins == 0) throw new ScriptException("the part has no pins: add them with Pin(…)");
        var id = "script:" + string.Concat(_name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-'));
        var part = _box.Count > 0
            ? BuiltInParts.IcBox(id, _name, _prefix, _value, _box, _category)
            : new Part(id, _name, _category, _prefix, Drawing(), Unit.None, _value);
        var pins = part.Symbol.Pins;
        if (pins.GroupBy(p => p.Number).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ScriptException($"two pins have the number {twice.Key}");
        if (pins.GroupBy(p => p.Position).FirstOrDefault(g => g.Count() > 1) is { } same) throw new ScriptException($"the pins {string.Join(" and ", same.Select(p => p.Name))} are at the same place");
        return part with { Script = code, Description = _description, Footprint = OwnFootprint(pins) ?? _footprint, Spice = Model(pins) };
    }

    private Symbol Drawing()
    {
        if (_body is { } b) return _symbol.Build(b.X1, b.Y1, b.X2, b.Y2, showPinNumbers: _drawnPins > 3);
        // Where the pins' lines end is the body, if nobody says.
        var loose = _symbol.Build(0, 0, 0, 0);
        var inner = loose.Pins.Select(p => new Core.Geometry.Rect(p.Inner, p.Inner)).Aggregate((a, c) => a.Union(c)).Inflate(SymbolBuilder.U / 4);
        return loose with { Body = inner, ShowPinNumbers = _drawnPins > 3 };
    }

    private string? OwnFootprint(ImmutableArray<SymbolPin> pins)
    {
        if (_pads.Count == 0) return null;
        if (_pads.FirstOrDefault(p => !pins.Any(x => x.Number == p.Name || x.Name == p.Name)) is { Name: { } unknown }) throw new ScriptException($"the footprint has a lead {unknown}, but the part no such pin");
        if (_pads.GroupBy(p => p.Hole).Any(g => g.Count() > 1)) throw new ScriptException("two leads of the footprint are in the same hole");
        // Leads go by the pins' numbers, and the first one is at the origin.
        var origin = _pads[0].Hole;
        var pads = _pads.Select(p => (pins.FirstOrDefault(x => x.Number == p.Name || x.Name == p.Name)!.Number, p.Hole - origin)).ToList();
        var body = _footprintBody?.Body ?? _pads.Select(p => Rect2.FromCenter(p.Hole, 1, 1)).Aggregate((a, b) => a.Union(b));
        var moved = new Rect2(body.Min - (Vec2)origin, body.Max - (Vec2)origin);
        var id = CustomFootprint.Id(_name, pads, moved, _footprintBody?.Height ?? 5);
        return CustomFootprint.Parse(id) is not null ? id : throw new ScriptException("the footprint is too large, or has too many leads");
    }

    private SpiceModel? Model(ImmutableArray<SymbolPin> pins)
    {
        if (_spice is not null && OnStep is not null) throw new ScriptException("a part has either a SPICE model or a Step, not both");
        if (OnStep is not null)
        {
            if (!pins.Any(p => p.Type == PinType.Output)) throw new ScriptException("a programmed part needs a pin of the type Output to drive");
            return new(SpiceKind.Behaviour, [.. _order]) { OutputOhms = OutputOhms };
        }
        if (_spice is null) return null;
        var text = _spice.ReplaceLineEndings("\n").Trim();
        var first = text.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith(".subckt", StringComparison.OrdinalIgnoreCase))?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (first is null || first.Length < 2) throw new ScriptException("Spice needs a .subckt");
        if (first.Skip(2).TakeWhile(w => !w.Contains('=', StringComparison.Ordinal) && !w.Equals("PARAMS:", StringComparison.OrdinalIgnoreCase)).Count() != pins.Length)
        {
            throw new ScriptException($"the .subckt {first[1]} must have a node for each of the {pins.Length} pins");
        }
        return new(SpiceKind.Subcircuit, [.. _order]) { Model = new(first[1], text) };
    }
}
