using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Formats;

/// <summary>
/// Reads KiCad's symbol libraries (<c>.kicad_sym</c>, version 6 and later) and footprints (<c>.kicad_mod</c>) as parts and
/// grid footprints. A symbol of several units becomes one with its units side by side. The holes of a footprint that is
/// not on the 2.54 mm grid move to the nearest free ones, as its leads would be bent.
/// </summary>
public static class KiCadLibrary
{
    /// <summary>The ids of parts imported from a KiCad library start with this.</summary>
    public const string Prefix = "kicad:";

    private const long Grid = Units.SchematicGrid;

    private static readonly string[] PChannelWords = ["P-CHANNEL", "PMOS", "P-MOS", "PJF", "P-JFET", "PCHANNEL"];
    private static readonly string[] BodyLayers = ["F.Fab", "F.SilkS", "F.CrtYd"];
    private static readonly string[] LinePoints = ["start", "mid", "end"];

    /// <summary>The symbols of a library.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="library">The library's name, for the parts' ids and category.</param>
    /// <param name="notes">Gets what could not be taken over as it was.</param>
    /// <exception cref="FormatException">It is not a KiCad symbol library.</exception>
    public static ImmutableArray<Part> ReadSymbols(string text, string library, IList<string> notes)
    {
        if (SExpr.Parse(text) is not SList { Head: "kicad_symbol_lib" } root) throw new FormatException("it is not a KiCad symbol library (of version 6 or later)");
        var symbols = root.Children("symbol").Where(s => Name(s) is not null).GroupBy(s => Name(s)!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var parts = ImmutableArray.CreateBuilder<Part>();
        foreach (var (name, symbol) in symbols)
        {
            // Power symbols are our ports, not parts.
            if (symbol.Child("power") is not null) continue;
            // A derived symbol has its parent's drawing and its own properties.
            var drawing = symbol;
            for (var i = 0; i < 10 && drawing.Value("extends") is { } parent && symbols.TryGetValue(parent, out var up); ++i) drawing = up;
            if (ReadSymbol(symbol, drawing, name, library, notes) is { } part) parts.Add(part);
        }
        return parts.ToImmutable();
    }

    private static string? Name(SList list) => list.Items.Count > 1 && list.Items[1] is SAtom a ? a.Value : null;

    private static string? Property(SList symbol, SList drawing, string name)
    {
        foreach (var s in new[] { symbol, drawing })
        {
            foreach (var p in s.Children("property"))
            {
                if (p.Items.Count > 2 && Name(p) == name && p.Items[2] is SAtom value && value.Value.Length > 0 && value.Value != "~") return value.Value;
            }
        }
        return null;
    }

    private static bool Hidden(SList? list) =>
        list is not null && (list.Items.OfType<SAtom>().Any(a => a.Value == "hide") || list.Value("hide") is "yes" or "true");

    private static Part? ReadSymbol(SList symbol, SList drawing, string name, string library, IList<string> notes)
    {
        // Sub-symbols are called NAME_unit_style: unit 0 is common to all units, style 2 the De Morgan alternative.
        var units = new SortedDictionary<int, List<SList>>();
        foreach (var sub in drawing.Children("symbol"))
        {
            var ends = (Name(sub) ?? "").Split('_');
            if (ends.Length < 3 || !int.TryParse(ends[^2], out var unit) || !int.TryParse(ends[^1], out var style) || style > 1) continue;
            if (!units.TryGetValue(unit, out var list)) units[unit] = list = [];
            list.Add(sub);
        }
        if (units.Count == 0) units[1] = [drawing];
        var common = units.GetValueOrDefault(0) ?? [];
        units.Remove(0);
        if (units.Count == 0) units[1] = [];

        var (pins, shapes) = (new List<SymbolPin>(), new List<Shape>());
        var showNames = !Hidden(drawing.Child("pin_names"));
        var (right, moved) = (0L, false);
        foreach (var (unit, subs) in units)
        {
            var (unitPins, unitShapes) = (new List<SymbolPin>(), new List<Shape>());
            foreach (var sub in unit == units.Keys.First() ? [.. common, .. subs] : common.Where(c => !c.Children("pin").Any()).Concat(subs))
            {
                foreach (var item in sub.Items.OfType<SList>())
                {
                    if (item.Head == "pin")
                    {
                        if (Pin(item, showNames, ref moved) is { } pin) unitPins.Add(pin);
                    }
                    else if (Shape(item) is { } shape)
                    {
                        unitShapes.Add(shape);
                    }
                }
            }
            if (unitPins.Count + unitShapes.Count == 0) continue;
            var bounds = Extent(unitShapes, unitPins, withPins: true);
            // The next unit stands to the right of the last, two grid steps clear of it.
            var shift = new Point(pins.Count + shapes.Count == 0 ? 0 : (long)Math.Ceiling((double)(right + 2 * Grid - bounds.Min.X) / (2 * Grid)) * 2 * Grid, 0);
            pins.AddRange(unitPins.Select(p => p with { Position = p.Position + shift, Inner = p.Inner + shift }));
            shapes.AddRange(unitShapes.Select(s => Move(s, shift)));
            right = bounds.Max.X + shift.X;
        }
        if (pins.Count == 0) return null;
        if (units.Count > 1)
        {
            // Held in the middle, not at the first unit.
            var back = -Extent(shapes, pins, withPins: true).Center.Snap(2 * Grid);
            pins = [.. pins.Select(p => p with { Position = p.Position + back, Inner = p.Inner + back })];
            shapes = [.. shapes.Select(s => Move(s, back))];
        }
        if (moved) notes.Add($"{name}: some pins were off the 50 mil grid and moved onto it");
        var kept = pins.DistinctBy(p => p.Number).ToImmutableArray();

        var reference = new string([.. (Property(symbol, drawing, "Reference") ?? "U").TakeWhile(char.IsLetter)]);
        if (reference.Length == 0) reference = "U";
        var description = Property(symbol, drawing, "Description") ?? Property(symbol, drawing, "ki_description") ?? "";
        var keywords = (Property(symbol, drawing, "ki_keywords") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var drawn = new Symbol(kept, Extent(shapes, pins, withPins: false), [.. shapes], kept.Length > 3 && !Hidden(drawing.Child("pin_numbers")));
        var part = new Part(Prefix + library + ":" + name, name, "KiCad: " + library, reference, drawn, Unit.None, Property(symbol, drawing, "Value") ?? name)
        {
            Description = description,
            Keywords = [.. keywords],
            Footprint = Property(symbol, drawing, "Footprint"),
        };
        return WithSpice(part);
    }

    /// <summary>What a part is electrically, told from its designator, its pins' names and its description.</summary>
    private static Part WithSpice(Part part)
    {
        var names = part.Symbol.Pins.Select(p => p.Name).ToList();
        bool Has(params string[] wanted) => names.Count == wanted.Length && wanted.All(w => names.Contains(w, StringComparer.OrdinalIgnoreCase));
        var about = $"{part.Name} {part.Description} {string.Join(' ', part.Keywords)}".ToUpperInvariant();
        Part Simple(SpiceKind kind, Unit unit, string value) => part with
        {
            Spice = new(kind, [.. names]),
            ValueUnit = unit,
            DefaultValue = ValueText.TryParse(part.DefaultValue, unit, out _) ? part.DefaultValue : value,
        };
        SpiceModel Of(SpiceKind kind, string polarity, params string[] pins) =>
            new(kind, [.. pins.Select(p => names.First(n => string.Equals(n, p, StringComparison.OrdinalIgnoreCase)))]) { Polarity = polarity };
        return part.ReferencePrefix.ToUpperInvariant() switch
        {
            "R" when names.Count == 2 => Simple(SpiceKind.Resistor, Unit.Ohm, "10k"),
            "C" when names.Count == 2 => Simple(SpiceKind.Capacitor, Unit.Farad, "100n"),
            "L" when names.Count == 2 => Simple(SpiceKind.Inductor, Unit.Henry, "10m"),
            "D" when Has("A", "K") => part with { Spice = Of(SpiceKind.Diode, "", "A", "K") },
            "Q" when Has("C", "B", "E") => part with { Spice = Of(SpiceKind.Bjt, about.Contains("PNP", StringComparison.Ordinal) ? "PNP" : "NPN", "C", "B", "E") },
            "Q" when Has("D", "G", "S") => about.Contains("JFET", StringComparison.Ordinal) || about.Contains("NJF", StringComparison.Ordinal) || about.Contains("PJF", StringComparison.Ordinal)
                ? part with { Spice = Of(SpiceKind.Jfet, PChannel(about) ? "PJF" : "NJF", "D", "G", "S") }
                : part with { Spice = Of(SpiceKind.Mosfet, PChannel(about) ? "PMOS" : "NMOS", "D", "G", "S") },
            _ => part,
        };
    }

    private static bool PChannel(string about) => PChannelWords.Any(w => about.Contains(w, StringComparison.Ordinal));

    private static double Number(SList list, int index) =>
        list.Items.Count > index && list.Items[index] is SAtom a && double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Math.Abs(v) < 1e4
            ? v : throw new FormatException($"({list.Head} …) lacks a number");

    // KiCad's symbols have Y up.
    private static Point At(SList list, int index = 1) => Point.FromMm(Number(list, index), -Number(list, index + 1));

    private static SymbolPin? Pin(SList pin, bool showNames, ref bool moved)
    {
        if (pin.Child("at") is not { } at || pin.Value("number") is not { Length: > 0 } number) return null;
        var exact = At(at);
        var position = exact.Snap(Grid);
        moved |= Point.Manhattan(exact, position) > Units.Mil;
        var length = pin.Child("length") is { } l ? Units.FromMm(Number(l, 1)) : 0;
        var angle = at.Items.Count > 3 ? Number(at, 3) : 0;
        var along = ((((int)Math.Round(angle) % 360) + 360) % 360) switch
        {
            90 => new Point(0, -length),
            180 => new Point(-length, 0),
            270 => new Point(0, length),
            _ => new Point(length, 0),
        };
        var name = pin.Value("name") is { Length: > 0 } n && n != "~" ? n : number;
        var type = pin.Items.Count > 1 && pin.Items[1] is SAtom t ? t.Value switch
        {
            "input" => PinType.Input,
            "output" or "open_collector" or "open_emitter" => PinType.Output,
            "bidirectional" or "tri_state" => PinType.Bidirectional,
            "power_in" => PinType.PowerIn,
            "power_out" => PinType.PowerOut,
            "no_connect" => PinType.NotConnected,
            _ => PinType.Passive,
        } : PinType.Passive;
        return new(number, name, position, exact + along, type, showNames && name != number && !Hidden(pin));
    }

    private static Fill FillOf(SList shape) => shape.Child("fill")?.Value("type") switch
    {
        "outline" => Fill.Solid,
        "background" => Fill.Background,
        _ => Fill.None,
    };

    private static Shape? Shape(SList s)
    {
        switch (s.Head)
        {
            case "rectangle" when s.Child("start") is { } a && s.Child("end") is { } b:
                return new RectShape(Rect.FromCorners(At(a), At(b)), FillOf(s));
            case "circle" when s.Child("center") is { } c && s.Child("radius") is { } r:
                return new CircleShape(At(c), Units.FromMm(Number(r, 1)), FillOf(s));
            case "polyline" or "bezier" when s.Child("pts") is { } pts:
                var width = s.Child("stroke")?.Child("width") is { } w ? Number(w, 1) : 0;
                // KiCad's usual line is 0.254 mm; only a deliberately thick one (a capacitor's plate) is kept.
                return new PolylineShape([.. pts.Children("xy").Select(p => At(p))], FillOf(s), width > 0.3 ? Units.FromMm(width) : 0);
            case "arc" when s.Child("start") is { } a && s.Child("mid") is { } m && s.Child("end") is { } b:
                return Arc(At(a), At(m), At(b));
            case "text" when Name(s) is { } text && s.Child("at") is { } at:
                var size = s.Child("effects")?.Child("font")?.Child("size") is { } height ? Number(height, 1) : 1.27;
                return new TextShape(At(at), text, Units.FromMm(size));
            default:
                return null;
        }
    }

    private static Shape Arc(Point a, Point m, Point b)
    {
        var (ax, ay, bx, by, cx, cy) = ((double)a.X, (double)a.Y, (double)m.X, (double)m.Y, (double)b.X, (double)b.Y);
        var d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
        if (Math.Abs(d) < 1e3) return new PolylineShape([a, m, b]);
        var x = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) + (cx * cx + cy * cy) * (ay - by)) / d;
        var y = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) + (cx * cx + cy * cy) * (bx - ax)) / d;
        static double Turn(double degrees) => (degrees % 360 + 360) % 360;
        double Angle(Point p) => Math.Atan2(p.Y - y, p.X - x) * 180 / Math.PI;
        var start = Turn(Angle(a));
        var (toMiddle, toEnd) = (Turn(Angle(m) - start), Turn(Angle(b) - start));
        return new ArcShape(new((long)Math.Round(x), (long)Math.Round(y)), (long)Math.Round(Math.Sqrt((ax - x) * (ax - x) + (ay - y) * (ay - y))), start, toMiddle < toEnd ? toEnd : toEnd - 360);
    }

    private static Shape Move(Shape shape, Point by) => shape switch
    {
        PolylineShape p => p with { Points = [.. p.Points.Select(q => q + by)] },
        RectShape r => r with { Rect = new(r.Rect.Min + by, r.Rect.Max + by) },
        CircleShape c => c with { Center = c.Center + by },
        ArcShape a => a with { Center = a.Center + by },
        TextShape t => t with { Position = t.Position + by },
        _ => shape,
    };

    private static Rect Extent(List<Shape> shapes, List<SymbolPin> pins, bool withPins)
    {
        var points = new List<Point>();
        foreach (var shape in shapes)
        {
            switch (shape)
            {
                case PolylineShape p:
                    points.AddRange(p.Points);
                    break;
                case RectShape r:
                    points.AddRange([r.Rect.Min, r.Rect.Max]);
                    break;
                case CircleShape c:
                    points.AddRange([c.Center - new Point(c.Radius, c.Radius), c.Center + new Point(c.Radius, c.Radius)]);
                    break;
                case ArcShape a:
                    foreach (var along in new[] { 0, 0.25, 0.5, 0.75, 1 })
                    {
                        var (sin, cos) = Math.SinCos((a.StartDegrees + a.SweepDegrees * along) * Math.PI / 180);
                        points.Add(a.Center + new Point((long)(a.Radius * cos), (long)(a.Radius * sin)));
                    }
                    break;
            }
        }
        points.AddRange(pins.Select(p => p.Inner));
        if (withPins) points.AddRange(pins.Select(p => p.Position));
        return Rect.Bounding(points) ?? new(Point.Zero, Point.Zero);
    }

    /// <summary>A footprint's holes on a 2.54 mm grid; null (with a note) if it has no leads to put through holes.</summary>
    /// <exception cref="FormatException">It is not a KiCad footprint.</exception>
    public static (string Name, string Id)? ReadFootprint(string text, IList<string> notes)
    {
        if (SExpr.Parse(text) is not SList { Head: "footprint" or "module" } root || Name(root) is not { } name) throw new FormatException("it is not a KiCad footprint");
        name = name[(name.IndexOf(':', StringComparison.Ordinal) + 1)..];
        const double pitch = 2.54;
        var pads = new List<(string Name, Vec2 At)>();
        foreach (var pad in root.Children("pad"))
        {
            if (Name(pad) is not { Length: > 0 } number || pad.Items.Count < 3 || pad.Items[2] is not SAtom { Value: "thru_hole" } || pad.Child("at") is not { } at) continue;
            pads.Add((number, new Vec2(Number(at, 1), Number(at, 2)) / pitch));
        }
        if (pads.Count == 0)
        {
            notes.Add($"{name} has no leads that go through holes, so it cannot go on a perfboard");
            return null;
        }
        var origin = pads[0].At;
        var taken = new HashSet<GridPoint>();
        var holes = new List<(string Name, GridPoint Hole)>();
        var bent = false;
        var spread = Spread([.. pads.Select(p => p.At - origin)]);
        foreach (var (number, at) in pads)
        {
            var exact = (at - origin) * spread;
            var nearest = exact.Round();
            // The nearest free hole, looking further and further out; along the footprint's own direction if two are as near.
            var hole = Enumerable.Range(0, 40).SelectMany(r => Around(nearest, r)).Where(h => !taken.Contains(h))
                .OrderBy(h => (new Vec2(h.X, h.Y) - exact).Length + (OnLine(h, exact) ? 0 : 1e-3)).First();
            bent |= (new Vec2(hole.X, hole.Y) - (at - origin)).Length > 0.16;
            taken.Add(hole);
            holes.Add((number, hole));
        }
        if (bent) notes.Add($"{name} is not on the 2.54 mm grid: its leads go to the nearest free holes");

        // The body is what the fabrication layer draws, else the silkscreen, else the courtyard.
        var body = BodyLayers.Select(layer => Drawn(root, layer)).FirstOrDefault(r => r is not null) is { } drawn
            ? new Rect2(drawn.Min / pitch - origin, drawn.Max / pitch - origin)
            : holes.Aggregate(Rect2.FromCenter(holes[0].Hole, 0.6, 0.6), (r, h) => r.Union(Rect2.FromCenter(h.Hole, 0.6, 0.6)));
        return (name, CustomFootprint.Id(name, holes, body, 5));
    }

    // Leads in one row closer than the holes (a TO-92's, 1.27 mm apart) are spread until each has its own hole in the row.
    private static double Spread(List<Vec2> pads)
    {
        var inRow = pads.All(p => Math.Abs(p.Y) < 0.01) || pads.All(p => Math.Abs(p.X) < 0.01);
        if (!inRow || pads.Count < 2) return 1;
        var along = pads.Select(p => p.X + p.Y).Order().ToList();
        var closest = along.Zip(along.Skip(1), (a, b) => b - a).Min();
        return closest is > 0.01 and < 0.9 ? 1 / closest : 1;
    }

    private static bool OnLine(GridPoint hole, Vec2 exact) => Math.Abs(hole.Y - exact.Y) < 0.01 || Math.Abs(hole.X - exact.X) < 0.01;

    private static IEnumerable<GridPoint> Around(GridPoint centre, int distance)
    {
        if (distance > 4) yield break;
        for (var dy = -distance; dy <= distance; ++dy)
        {
            for (var dx = -distance; dx <= distance; ++dx)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == distance) yield return centre + new GridPoint(dx, dy);
            }
        }
    }

    private static Rect2? Drawn(SList root, string layer)
    {
        Rect2? bounds = null;
        void Add(double x, double y) => bounds = bounds is { } b ? b.Union(new(new(x, y), new(x, y))) : new(new(x, y), new(x, y));
        foreach (var item in root.Items.OfType<SList>().Where(i => i.Head is "fp_line" or "fp_rect" or "fp_circle" or "fp_arc" or "fp_poly" && i.Value("layer") == layer))
        {
            if (item.Head == "fp_circle" && item.Child("center") is { } c && item.Child("end") is { } e)
            {
                var (x, y) = (Number(c, 1), Number(c, 2));
                var r = new Vec2(Number(e, 1) - x, Number(e, 2) - y).Length;
                Add(x - r, y - r);
                Add(x + r, y + r);
                continue;
            }
            foreach (var p in LinePoints.Select(item.Child).OfType<SList>().Concat(item.Child("pts")?.Children("xy") ?? [])) Add(Number(p, 1), Number(p, 2));
        }
        return bounds;
    }
}
