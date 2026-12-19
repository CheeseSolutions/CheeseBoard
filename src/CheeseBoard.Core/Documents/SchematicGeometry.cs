using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Documents;

/// <summary>What is under a point of the schematic.</summary>
public abstract record SchematicHit;

/// <summary>A pin end of a component.</summary>
public sealed record PinHit(PinRef Pin, Point At) : SchematicHit;

/// <summary>A component's body.</summary>
public sealed record ComponentHit(ComponentId Id) : SchematicHit;

/// <summary>A wire, a label or a power port.</summary>
public sealed record ElementHit(ElementId Id) : SchematicHit;

/// <summary>Geometry questions about a schematic: hit testing, bounds, junctions.</summary>
public static class SchematicGeometry
{
    /// <summary>The world positions of a component's pin ends.</summary>
    public static IEnumerable<(string Pin, Point At)> PinEnds(Project project, SchematicComponent component)
    {
        var part = project.FindPart(component.PartId);
        if (part is null) yield break;
        foreach (var pin in part.Symbol.Pins)
        {
            yield return (pin.Number, component.Placement.Apply(pin.Position));
        }
    }

    /// <summary>A component's bounds in the world: its body and pins.</summary>
    public static Rect Bounds(Project project, SchematicComponent component)
    {
        var part = project.FindPart(component.PartId);
        if (part is null) return new Rect(component.Placement.Offset, component.Placement.Offset);
        var body = component.Placement.Apply(part.Symbol.Body);
        foreach (var (_, at) in PinEnds(project, component))
        {
            body = body.Include(at);
        }
        return body;
    }

    /// <summary>The space a supply or ground symbol takes, with a supply's name.</summary>
    public static Rect Bounds(PowerPort port)
    {
        var p = port.Position;
        if (port.Style == PowerStyle.Ground) return new(p + Mm(-1.3, 0), p + Mm(1.3, 2.4));
        var half = Math.Max(1.3, TextWidth(port.Net) / 2);
        return new(p + Mm(-half, -1.6 - TextHeight), p + Mm(half, 0));
    }

    /// <summary>The space a net label takes: its point and its name (about).</summary>
    public static Rect Bounds(NetLabel label)
    {
        var p = label.Position;
        var width = TextWidth(label.Name);
        return label.Rotation switch
        {
            Rotation.R180 => new(p + Mm(-0.5 - width, -0.9), p + Mm(0.3, 0.9)),
            Rotation.R90 => new(p + Mm(-width / 2, -0.3), p + Mm(width / 2, 0.5 + TextHeight)),
            Rotation.R270 => new(p + Mm(-width / 2, -0.5 - TextHeight), p + Mm(width / 2, 0.3)),
            _ => new(p + Mm(-0.3, -0.9), p + Mm(0.5 + width, 0.9)),
        };
    }

    /// <summary>
    /// Where a wire clicked at a point should start or end: the pin there, or the connection point of the label, supply or
    /// ground whose symbol is there. Null over anything else.
    /// </summary>
    public static Point? ConnectionAt(Project project, Point p, long tolerance) => HitTest(project, p, tolerance) switch
    {
        PinHit pin => pin.At,
        ElementHit e when project.Schematic.Ports.FirstOrDefault(o => o.Id == e.Id) is { } port => port.Position,
        ElementHit e when project.Schematic.Labels.FirstOrDefault(l => l.Id == e.Id) is { } label => label.Position,
        _ => null,
    };

    // The canvas draws names in 1.4 mm text.
    private const double TextHeight = 1.4;

    private static double TextWidth(string text) => text.Length * TextHeight * 0.6;

    /// <summary>About how wide the canvas draws a text.</summary>
    internal static long TextWidthOf(string text) => Units.FromMm(TextWidth(text));

    private static Point Mm(double x, double y) => new(Units.FromMm(x), Units.FromMm(y));

    /// <summary>
    /// The topmost item within <paramref name="tolerance"/> of a point: pin ends first (to start wires on), then labels and
    /// ports, then wires, then component bodies.
    /// </summary>
    public static SchematicHit? HitTest(Project project, Point p, long tolerance)
    {
        var s = project.Schematic;
        SchematicHit? best = null;
        var bestDistance = double.MaxValue;
        foreach (var c in s.Components)
        {
            foreach (var (pin, at) in PinEnds(project, c))
            {
                var d = Point.Distance(p, at);
                if (d <= tolerance && d < bestDistance)
                {
                    best = new PinHit(new(c.Id, pin), at);
                    bestDistance = d;
                }
            }
        }
        if (best is not null) return best;
        foreach (var l in s.Labels)
        {
            if (Point.Distance(p, l.Position) <= tolerance * 2 || Bounds(l).Contains(p)) return new ElementHit(l.Id);
        }
        foreach (var o in s.Ports)
        {
            if (Point.Distance(p, o.Position) <= tolerance * 2 || Bounds(o).Contains(p)) return new ElementHit(o.Id);
        }
        for (var i = s.Wires.Length - 1; i >= 0; --i)
        {
            if (DistanceToSegment(p, s.Wires[i].A, s.Wires[i].B) <= tolerance) return new ElementHit(s.Wires[i].Id);
        }
        for (var i = s.Components.Length - 1; i >= 0; --i)
        {
            var part = project.FindPart(s.Components[i].PartId);
            if (part is not null && s.Components[i].Placement.Apply(part.Symbol.Body).Inflate(tolerance).Contains(p)) return new ComponentHit(s.Components[i].Id);
        }
        return null;
    }

    /// <summary>Every item lying entirely inside a rectangle.</summary>
    public static Selection ItemsInside(Project project, Rect area)
    {
        var s = project.Schematic;
        return new(
            [.. s.Components.Where(c => Contains(area, Bounds(project, c))).Select(c => c.Id)],
            [
                .. s.Wires.Where(w => area.Contains(w.A) && area.Contains(w.B)).Select(w => w.Id),
                .. s.Labels.Where(l => area.Contains(l.Position)).Select(l => l.Id),
                .. s.Ports.Where(o => area.Contains(o.Position)).Select(o => o.Id),
            ]);
    }

    /// <summary>
    /// Where to draw junction dots: points where three or more wire ends and pins meet, and wire ends (or pins) in the
    /// middle of another wire.
    /// </summary>
    public static ImmutableArray<Point> Junctions(Project project)
    {
        var s = project.Schematic;
        var counts = new Dictionary<Point, int>();
        void Count(Point p) => counts[p] = counts.GetValueOrDefault(p) + 1;
        foreach (var w in s.Wires)
        {
            Count(w.A);
            Count(w.B);
        }
        var pins = s.Components.SelectMany(c => PinEnds(project, c).Select(e => e.At)).ToList();
        foreach (var at in pins)
        {
            if (counts.ContainsKey(at)) Count(at);
        }
        var result = new HashSet<Point>(counts.Where(kv => kv.Value >= 3).Select(kv => kv.Key));
        foreach (var w in s.Wires)
        {
            foreach (var p in counts.Keys.Concat(pins))
            {
                if (p != w.A && p != w.B && SchematicNetlist.OnSegment(p, w.A, w.B)) result.Add(p);
            }
        }
        return [.. result.OrderBy(p => p.Y).ThenBy(p => p.X)];
    }

    /// <summary>The distance from a point to a segment.</summary>
    public static double DistanceToSegment(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0) return Point.Distance(p, a);
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        double cx = a.X + t * dx - p.X, cy = a.Y + t * dy - p.Y;
        return Math.Sqrt(cx * cx + cy * cy);
    }

    private static bool Contains(Rect outer, Rect inner) => outer.Contains(inner.Min) && outer.Contains(inner.Max);
}
