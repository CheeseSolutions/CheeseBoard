using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Formats;

/// <summary>
/// LTspice's symbols as parts, with our artwork but their pins exactly where LTspice has them, so an imported drawing's
/// wires still meet them. LTspice's unit is a 16th of its grid: 16 of them are one step of ours.
/// </summary>
internal static partial class LtspiceParts
{
    public const string Prefix = "ltspice:";

    private const double U = SymbolBuilder.U;

    /// <summary>The symbols with a part, by LTspice's name (without its folder), drawn at one grid step for 16 units.</summary>
    public static Part? Standard(string symbol)
    {
        var name = symbol.ToUpperInvariant();
        return name switch
        {
            "RES" or "EUROPEANRESISTOR" => Two(BuiltInParts.Resistor(), name, (0.5, 0.5), (0.5, 3)),
            "RES2" => Two(BuiltInParts.Resistor(), name, (0.5, 0), (0.5, 2), 0.8),
            "CAP" or "EUROPEANCAP" => Two(BuiltInParts.Capacitor(), name, (0.5, 0), (0.5, 2)),
            "POLCAP" or "EUROPEANPOLCAP" => Two(BuiltInParts.ElectrolyticCapacitor(), name, (0.5, 0), (0.5, 2)),
            "IND" or "IND2" => Two(BuiltInParts.Inductor(), name, (0.5, 0.5), (0.5, 3)),
            "DIODE" or "SCHOTTKY" or "VARACTOR" => Two(BuiltInParts.Diode(BuiltInParts.DiodeKind.Rectifier), name, (0.5, 0), (0.5, 2), first: "A"),
            "ZENER" or "TVSDIODE" => Two(BuiltInParts.Diode(BuiltInParts.DiodeKind.Zener), name, (0.5, 0), (0.5, 2), first: "A"),
            "LED" => Two(BuiltInParts.Diode(BuiltInParts.DiodeKind.Led), name, (0.5, 0), (0.5, 2), first: "A"),
            "VOLTAGE" => Two(BuiltInParts.VoltageSource(), name, (0, 0.5), (0, 3)),
            "SIGNAL" => Two(BuiltInParts.SignalSource(), name, (0, 0.5), (0, 3)),
            "BATTERY" => Two(BuiltInParts.Battery(), name, (0, 0.5), (0, 3)),
            "CELL" => Two(BuiltInParts.Battery(), name, (0, 0), (0, 2)),
            "NPN" or "NPN2" or "NPN3" or "NPN4" or "PNP" or "PNP4" or "PNP2" or "LPNP" => Three(BuiltInParts.Bjt(name.Contains("PNP", StringComparison.Ordinal)), name, (1, 1.5), [("C", 2, 0), ("B", 0, 1.5), ("E", 2, 3)]),
            "NJF" or "PJF" => Three(BuiltInParts.Jfet(name == "PJF"), name, (0.5, 1.5), [("D", 1.5, 0), ("G", 0, 2), ("S", 1.5, 3)]),
            "NMOS" or "PMOS" => Three(BuiltInParts.Mosfet(pChannel: name == "PMOS"), name, (0.5, 1.5), [("D", 1.5, 0), ("G", 0, 2.5), ("S", 1.5, 3)]),
            "NMOS4" or "PMOS4" => WithBulk(Three(BuiltInParts.Mosfet(pChannel: name == "PMOS4"), name, (0.5, 1.5), [("D", 1.5, 0), ("G", 0, 2.5), ("S", 1.5, 3)])),
            "CURRENT" => CurrentSource(),
            "E" or "E2" or "G" or "G2" => Controlled(name),
            "OPAMP" => OpAmp(supplies: false),
            "TRIODE" => Triode(),
            "PENTODE" => Pentode(),
            _ => null,
        };
    }

    /// <summary>
    /// The op-amps of LTspice's OpAmps folder that have five pins share one drawing, but for where it is held: the newer
    /// ones by the middle.
    /// </summary>
    public static Part OpAmp(bool supplies, bool centred = false)
    {
        var y = centred ? 0 : 2;
        var b = new SymbolBuilder().Pin("3", "+", -1, y + 0.5, 1, 0, 0, PinType.Input).Pin("2", "-", -1, y - 0.5, 1, 0, 0, PinType.Input).Pin("6", "OUT", 1, y, -1, 0, 0, PinType.Output);
        if (supplies) b.Pin("7", "V+", 0, y - 1, 0, 1, 0.5, PinType.PowerIn).Pin("4", "V-", 0, y + 1, 0, -1, 0.5, PinType.PowerIn);
        b.Polygon(Fill.Background, (-1, y - 1), (1, y), (-1, y + 1)).Text(-0.7, y + 0.5, "+", 0.5).Text(-0.7, y - 0.5, "−", 0.5);
        var part = BuiltInParts.OpAmp();
        return part with
        {
            Id = Prefix + (centred ? "opamp-centred" : supplies ? "opamp2" : "opamp"),
            // Its supply pins stand out of the body, so that its name is written beside them.
            Symbol = b.Build(-1, y - 0.75, 1, y + 0.75),
            Spice = supplies ? part.Spice : new(SpiceKind.Subcircuit, ["+", "-", "OUT"])
            {
                Model = new("IDEAL_OPAMP", ".subckt IDEAL_OPAMP INP INN OUT\nRIN INP INN 1T\nE1 INT 0 INP INN 100k\nROUT INT OUT 1\n.ends IDEAL_OPAMP"),
            },
        };
    }

    private static Point At((double X, double Y) p) => SymbolBuilder.P(p.X, p.Y);

    // One of our two-pin parts between two points, the one with the pin called `first` at the first of them.
    private static Part Two(Part part, string id, (double X, double Y) a, (double X, double Y) b, double shrink = 1, string? first = null)
    {
        var pins = part.Symbol.Pins;
        var (from, to) = first is null || pins[0].Name == first ? (pins[0], pins[1]) : (pins[1], pins[0]);
        // Ours lie or stand; LTspice's all stand, the first pin up.
        var along = to.Position - from.Position;
        var turn = Enum.GetValues<Rotation>().First(r => r.Apply(along) is { X: 0, Y: > 0 });
        var middle = new Point((At(a).X + At(b).X) / 2, (At(a).Y + At(b).Y) / 2);
        Point Map(Point p) => middle + Scale(turn.Apply(p), shrink);
        return part with
        {
            Id = Prefix + id.ToLowerInvariant(),
            Symbol = new(
                [.. pins.Select(p => p with { Position = p == from ? At(a) : At(b), Inner = Map(p.Inner) })],
                MapRect(part.Symbol.Body, Map), [.. part.Symbol.Shapes.Select(s => MapShape(s, Map, shrink, turn))]),
        };
    }

    private static Part Three(Part part, string id, (double X, double Y) middle, (string Pin, double X, double Y)[] ends)
    {
        Point Map(Point p) => p + At(middle);
        var pins = part.Symbol.Pins.Select(p =>
        {
            var end = ends.First(e => e.Pin == p.Name);
            var (position, inner) = (At((end.X, end.Y)), Map(p.Inner));
            // The lead runs straight to the symbol; a MOSFET's gate joins its plate from below.
            if (position.X != inner.X && position.Y != inner.Y) inner = new(position.X, Map(new(0, (long)(0.6 * U))).Y);
            return p with { Position = position, Inner = inner };
        });
        // LTspice draws its transistors without the circle, which would reach past the pins here.
        return part with
        {
            Id = Prefix + id.ToLowerInvariant(),
            Symbol = new([.. pins], MapRect(new(new((long)(-0.5 * U), -(long)U), new((long)U, (long)U)), Map), [.. part.Symbol.Shapes.Where(s => s is not CircleShape).Select(s => MapShape(s, Map, 1, Rotation.R0))]),
        };
    }

    /// <summary>A transistor with its pins numbered as the leads of its part number are, if that is known (BC547C → C 1, B 2, E 3).</summary>
    public static Part WithLeads(Part part, string value)
    {
        if (part.Symbol.Pins.Length != 3 || part.Spice is not { } spice || Pinouts.Find(spice.Kind, value) is not { } leads) return part;
        return part with
        {
            Id = $"{part.Id}:{leads}",
            Symbol = part.Symbol with { Pins = [.. part.Symbol.Pins.Select(p => p with { Number = (leads.IndexOf(p.Name, StringComparison.Ordinal) + 1).ToString(CultureInfo.InvariantCulture) })] },
        };
    }

    // The simulator's body is its source's; the pin is there for the drawing's wires.
    private static Part WithBulk(Part part)
    {
        Point Map(double x, double y) => SymbolBuilder.P(x + 0.5, y + 1.5);
        var tie = Map(0.5, 0.5);
        return part with
        {
            Symbol = part.Symbol with
            {
                Pins = part.Symbol.Pins.Add(new("4", "B", Map(1, 0), Map(0.5, 0))),
                Shapes = [.. part.Symbol.Shapes.Where(s => s is not PolylineShape { Points: [var a, var b] } || (a != tie && b != tie))],
            },
        };
    }

    private static Part CurrentSource() => new(
        Prefix + "current", "Current source", "Sources", "I",
        new SymbolBuilder().Pin("1", "+", 0, 0, 0, 1, 0.5).Pin("2", "-", 0, 2.5, 0, -1, 0.5)
            .Circle(0, 1.25, 0.75).Line(0, 0.75, 0, 1.75).Arrow(0, 0.75, 0, 1.75)
            .Build(-0.75, 0.5, 0.75, 2),
        Unit.None, "1m")
    { Spice = new(SpiceKind.Subcircuit, ["+", "-"]), Keywords = ["current source"] };

    private static Part Controlled(string id)
    {
        // E2 has its controlling pins the other way up.
        var (plus, minus) = id[^1] == '2' ? (2.5, 1.0) : (1.0, 2.5);
        // G drives its current from + to − through itself, and has + at the bottom.
        var current = id[0] == 'G';
        var (top, bottom) = current ? (("2", "-"), ("1", "+")) : (("1", "+"), ("2", "-"));
        return new(
            Prefix + id.ToLowerInvariant(), current ? "Controlled current source" : "Controlled voltage source", "Sources", id[..1],
            new SymbolBuilder().Pin(top.Item1, top.Item2, 0, 0.5, 0, 1, 0.5).Pin(bottom.Item1, bottom.Item2, 0, 3, 0, -1, 0.5).Pin("3", "P", -1.5, plus, 1, 0, 0.5).Pin("4", "N", -1.5, minus, 1, 0, 0.5)
                .Circle(0, 1.75, 0.75).Text(0, 1.4, current ? "−" : "+", 0.5).Text(0, 2.1, current ? "+" : "−", 0.5).Text(-0.85, plus, "+", 0.4).Text(-0.85, minus, "−", 0.4)
                .Build(-1, 1, 0.75, 2.5),
            Unit.None, "1")
        { Spice = new(SpiceKind.Subcircuit, ["+", "-", "P", "N"]), Keywords = ["controlled source"] };
    }

    private static Part Triode() => BuiltInParts.Triode() with
    {
        Id = Prefix + "triode",
        Symbol = new SymbolBuilder().Pin("1", "P", 0, -1.5, 0, 1, 0.9).Pin("2", "G", -1.5, 0, 1, 0, 1).Pin("3", "K", -1, 1.5, 0, -1, 0.7)
            .Circle(0, 0, 1.3).Line(-0.5, -0.6, 0.5, -0.6, 0.1).Line(-0.5, 0, -0.3, 0).Line(-0.1, 0, 0.1, 0).Line(0.3, 0, 0.5, 0)
            .Polyline(Fill.None, (-1, 0.8), (-0.5, 0.65), (0.5, 0.65), (0.5, 0.8))
            .Build(-1.3, -1.3, 1.3, 1.3),
    };

    private static Part Pentode() => BuiltInParts.Pentode() with
    {
        Id = Prefix + "pentode",
        Symbol = new SymbolBuilder().Pin("7", "P", 0, -2, 0, 1, 1).Pin("9", "G2", 1.5, 0, -1, 0, 0.8).Pin("2", "G1", -1.5, 0.5, 1, 0, 0.8).Pin("3", "K", -1, 2, 0, -1, 0.9).Pin("1", "G3", -1.5, -0.5, 1, 0, 0.8)
            .Circle(0, 0, 1.6).Line(-0.7, -1, 0.7, -1, 0.1)
            .Line(-0.7, -0.5, -0.4, -0.5).Line(-0.15, -0.5, 0.15, -0.5).Line(0.4, -0.5, 0.7, -0.5)
            .Line(-0.7, 0, -0.4, 0).Line(-0.15, 0, 0.15, 0).Line(0.4, 0, 0.7, 0)
            .Line(-0.7, 0.5, -0.4, 0.5).Line(-0.15, 0.5, 0.15, 0.5).Line(0.4, 0.5, 0.7, 0.5)
            .Line(-1, 1.1, 0.7, 1.1)
            .Build(-1.6, -1.6, 1.6, 1.6),
    };

    /// <summary>A symbol of an <c>.asy</c> file as a part with its drawing and pins; null if there are no pins in it.</summary>
    public static Part? Parse(string text, string name)
    {
        var pins = new List<(long X, long Y, string Name, int Order)>();
        var shapes = new List<Shape>();
        var (prefix, value) = ("X", name);
        static Point P(string x, string y) => new(long.Parse(x, CultureInfo.InvariantCulture) * Units.SchematicGrid / 16, long.Parse(y, CultureInfo.InvariantCulture) * Units.SchematicGrid / 16);
        foreach (var line in text.Split('\n'))
        {
            var w = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            try
            {
                switch (w)
                {
                    case ["PIN", var x, var y, ..]:
                        pins.Add((P(x, y).X, P(x, y).Y, "", pins.Count + 1));
                        break;
                    case ["PINATTR", "PinName", .. var rest] when pins.Count > 0:
                        pins[^1] = pins[^1] with { Name = string.Join('_', rest) };
                        break;
                    case ["PINATTR", "SpiceOrder", var n] when pins.Count > 0:
                        pins[^1] = pins[^1] with { Order = int.Parse(n, CultureInfo.InvariantCulture) };
                        break;
                    case ["SYMATTR", "Prefix", var p, ..]:
                        prefix = p;
                        break;
                    case ["SYMATTR", "Value", .. var rest]:
                        value = string.Join(' ', rest);
                        break;
                    case ["LINE", _, var x1, var y1, var x2, var y2, ..]:
                        shapes.Add(new PolylineShape([P(x1, y1), P(x2, y2)]));
                        break;
                    case ["RECTANGLE", _, var x1, var y1, var x2, var y2, ..]:
                        shapes.Add(new RectShape(Rect.FromCorners(P(x1, y1), P(x2, y2))));
                        break;
                    case ["CIRCLE", _, var x1, var y1, var x2, var y2, ..]:
                        var box = Rect.FromCorners(P(x1, y1), P(x2, y2));
                        shapes.Add(new CircleShape(box.Center, (box.Width + box.Height) / 4));
                        break;
                    case ["ARC", _, var x1, var y1, var x2, var y2, var xa, var ya, var xb, var yb, ..]:
                        // Counter-clockwise on the screen from the first point to the second.
                        var around = Rect.FromCorners(P(x1, y1), P(x2, y2));
                        double Angle(Point p) => Math.Atan2(p.Y - around.Center.Y, p.X - around.Center.X) * 180 / Math.PI;
                        var (from, to) = (Angle(P(xa, ya)), Angle(P(xb, yb)));
                        shapes.Add(new ArcShape(around.Center, (around.Width + around.Height) / 4, to, ((from - to) % 360 + 360) % 360));
                        break;
                }
            }
            catch (Exception e) when (e is FormatException or OverflowException)
            {
                // A line it cannot read is one stroke less.
            }
        }
        if (pins.Count == 0) return null;
        // Two pins of one name (several GNDs) are told apart by their number.
        var names = pins.GroupBy(p => p.Name).Where(g => g.Count() > 1 || g.Key.Length == 0).Select(g => g.Key).ToHashSet();
        var points = shapes.OfType<PolylineShape>().SelectMany(s => s.Points).Concat(shapes.OfType<RectShape>().SelectMany(r => new[] { r.Rect.Min, r.Rect.Max })).ToList();
        var body = Rect.Bounding(points.Count > 0 ? points : pins.Select(p => new Point(p.X, p.Y))) ?? default;
        var ordered = pins.OrderBy(p => p.Order).ToList();
        var symbolPins = ordered.Select(p => new SymbolPin(
            p.Order.ToString(CultureInfo.InvariantCulture), names.Contains(p.Name) ? $"{p.Name}{p.Order}" : p.Name, new(p.X, p.Y), new(p.X, p.Y), NameVisible: pins.Count > 3)).DistinctBy(p => p.Number).ToImmutableArray();
        return new(Prefix + "asy:" + name.ToLowerInvariant(), name, "LTspice", prefix.StartsWith('X') ? "U" : prefix[..1].ToUpperInvariant(), new(symbolPins, body, [.. shapes]), Unit.None, value);
    }

    /// <summary>The part at another size: two grid steps for 16 units, for drawings made on half LTspice's grid.</summary>
    public static Part Scaled(Part part, int scale)
    {
        if (scale == 1) return part;
        Point Map(Point p) => p * scale;
        return part with
        {
            Id = $"{part.Id}@{scale}",
            Symbol = part.Symbol with
            {
                Pins = [.. part.Symbol.Pins.Select(p => p with { Position = Map(p.Position), Inner = Map(p.Inner) })],
                Body = MapRect(part.Symbol.Body, Map),
                Shapes = [.. part.Symbol.Shapes.Select(s => MapShape(s, Map, scale, Rotation.R0))],
            },
        };
    }

    private static Point Scale(Point p, double by) => new((long)Math.Round(p.X * by), (long)Math.Round(p.Y * by));

    private static Rect MapRect(Rect r, Func<Point, Point> map) => Rect.FromCorners(map(r.Min), map(r.Max));

    private static Shape MapShape(Shape shape, Func<Point, Point> map, double scale, Rotation turn) => shape switch
    {
        PolylineShape p => p with { Points = [.. p.Points.Select(map)] },
        RectShape r => r with { Rect = MapRect(r.Rect, map) },
        CircleShape c => c with { Center = map(c.Center), Radius = (long)(c.Radius * scale) },
        ArcShape a => a with { Center = map(a.Center), Radius = (long)(a.Radius * scale), StartDegrees = a.StartDegrees + turn.Degrees() },
        TextShape t => t with { Position = map(t.Position) },
        _ => shape,
    };

    [GeneratedRegex(@"^\s*([-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?)\s*(meg|mil|[tgkmuµμnpf])?(\d*)", RegexOptions.IgnoreCase)]
    private static partial Regex NumberText();

    /// <summary>A number as LTspice reads it: M is milli, MEG mega, 4K7 is 4700, letters after it are ignored.</summary>
    public static bool TryNumber(string text, out double value)
    {
        value = 0;
        if (NumberText().Match(text) is not { Success: true } m || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        var rest = text[(m.Index + m.Length)..];
        // "2N3904" and "V1*2" are no numbers; "10kohm" and "5V" are.
        if (rest.Length > 0 && !char.IsLetter(rest[0]) && !char.IsWhiteSpace(rest[0]) && rest[0] != 'Ω') return false;
        if (m.Groups[3].Length > 0 && m.Groups[2].Length > 0)
        {
            if (m.Groups[1].Value.Contains('.', StringComparison.Ordinal)) return false;
            value = double.Parse(m.Groups[1].Value + "." + m.Groups[3].Value, CultureInfo.InvariantCulture);
        }
        value *= m.Groups[2].Value.ToLowerInvariant() switch
        {
            "t" => 1e12,
            "g" => 1e9,
            "meg" => 1e6,
            "k" => 1e3,
            "m" => 1e-3,
            "mil" => 25.4e-6,
            "u" or "µ" or "μ" => 1e-6,
            "n" => 1e-9,
            "p" => 1e-12,
            "f" => 1e-15,
            _ => 1,
        };
        return true;
    }
}
