using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Documents;

/// <summary>Which way a text runs from the point it is placed at.</summary>
public enum TextRun
{
    /// <summary>It starts at the point.</summary>
    Right,

    /// <summary>It is centred on the point.</summary>
    Centred,

    /// <summary>It ends at the point.</summary>
    Left,
}

/// <summary>Where a text goes: a point on its top edge, or on its bottom edge when it stands <paramref name="Above"/> the point.</summary>
public readonly record struct TextSpot(Point At, TextRun Run, bool Above);

/// <summary>Where a component's name and value go.</summary>
public readonly record struct TextSpots(TextSpot Designator, TextSpot Value);

/// <summary>
/// Places the names and values of a schematic's components: next to each part where its pins leave room, and somewhere
/// else around it when a wire, another part or another text is in the way there.
/// </summary>
public static class ComponentTexts
{
    /// <summary>The height of a line of text on the canvas (1.4 mm text).</summary>
    private static readonly long Line = Units.FromMm(1.9);

    private static readonly long Gap = Units.FromMm(0.4);

    /// <summary>The spots of every component whose part the project knows.</summary>
    public static IReadOnlyDictionary<ComponentId, TextSpots> Place(Project project)
    {
        var fixedAreas = new List<Rect>();
        var lines = new List<(Point A, Point B)>();
        var s = project.Schematic;
        foreach (var w in s.Wires) lines.Add((w.A, w.B));
        foreach (var l in s.Labels) fixedAreas.Add(SchematicGeometry.Bounds(l));
        foreach (var o in s.Ports) fixedAreas.Add(SchematicGeometry.Bounds(o));
        foreach (var c in s.Components)
        {
            if (project.FindPart(c.PartId) is not { } part) continue;
            fixedAreas.Add(c.Placement.Apply(part.Symbol.Body));
            foreach (var pin in part.Symbol.Pins) lines.Add((c.Placement.Apply(pin.Position), c.Placement.Apply(pin.Inner)));
            foreach (var text in part.Symbol.Shapes.OfType<TextShape>())
            {
                var at = c.Placement.Apply(text.Position);
                fixedAreas.Add(new Rect(at, at).Inflate(text.Size / 2));
            }
        }

        var result = new Dictionary<ComponentId, TextSpots>();
        var texts = new List<Rect>();
        var moving = new List<(SchematicComponent Component, List<TextSpots> Candidates, Surroundings Near)>();
        foreach (var c in s.Components)
        {
            if (project.FindPart(c.PartId) is not { } part) continue;
            var candidates = Candidates(c, part);
            var reach = candidates.SelectMany(p => Areas(c, p)).Aggregate((a, b) => a.Union(b));
            var near = new Surroundings([.. fixedAreas.Where(a => a.Overlaps(reach))], [.. lines.Where(l => Rect.FromCorners(l.A, l.B).Inflate(1).Overlaps(reach))]);
            // Whoever has room in the usual place gets it; the others look around for what is left.
            if (near.Cost(Areas(c, candidates[0]), texts) == 0) Take(c, candidates[0]);
            else moving.Add((c, candidates, near));
        }
        foreach (var (c, candidates, near) in moving) Take(c, candidates.MinBy(p => near.Cost(Areas(c, p), texts)));
        return result;

        void Take(SchematicComponent c, TextSpots spots)
        {
            result[c.Id] = spots;
            texts.AddRange(Areas(c, spots));
        }
    }

    /// <summary>The space a text takes at a spot (about: the Core has no fonts).</summary>
    public static Rect Area(string text, TextSpot spot)
    {
        var width = SchematicGeometry.TextWidthOf(text);
        var left = spot.Run switch
        {
            TextRun.Left => spot.At.X - width,
            TextRun.Centred => spot.At.X - (width / 2),
            _ => spot.At.X,
        };
        var top = spot.Above ? spot.At.Y - Line : spot.At.Y;
        // The letters leave some of the line's height free.
        return new(new(left, top + (Line / 8)), new(left + width, top + Line - (Line / 8)));
    }

    private static Rect[] Areas(SchematicComponent c, TextSpots spots) => [Area(c.Designator, spots.Designator), Area(c.Value, spots.Value)];

    // The usual place first; of equally good ones the earlier wins.
    private static List<TextSpots> Candidates(SchematicComponent c, Part part)
    {
        var body = c.Placement.Apply(part.Symbol.Body);
        List<Point> pins = [.. part.Symbol.Pins.Select(p => c.Placement.Apply(p.Position))];
        var bounds = pins.Aggregate(body, (r, p) => r.Include(p));
        var small = Units.FromMm(0.1);
        long right = Math.Max(body.Max.X, Math.Min(bounds.Max.X, body.Max.X + Units.FromMm(1.3))) + Units.FromMm(0.6),
            left = Math.Min(body.Min.X, Math.Max(bounds.Min.X, body.Min.X - Units.FromMm(1.3))) - Units.FromMm(0.6);

        var atRight = Split(right, body.Center.Y, TextRun.Right, small);
        var aboveAndBelow = new TextSpots(new(new(body.Center.X, body.Min.Y - Gap), TextRun.Centred, Above: true), new(new(body.Center.X, body.Max.Y + Gap), TextRun.Centred, Above: false));
        var cornerGap = Units.FromMm(0.2);
        var corners = new TextSpots(new(new(body.Max.X + cornerGap, body.Min.Y - cornerGap), TextRun.Right, Above: true), new(new(body.Max.X + cornerGap, body.Max.Y + cornerGap), TextRun.Right, Above: false));

        // Pins leaving at the top or bottom (an upright part, a transistor) put the text at the side; pins only at the
        // sides (a part lying down) put it above and below. Pins on every side (an IC box, an op-amp with its supplies):
        // at the right corners, clear of them all.
        var upright = pins.Any(p => p.Y < body.Min.Y || p.Y > body.Max.Y) || (pins.Count == 0 && body.Height >= body.Width);
        var allSides = upright && body.Width > Units.FromMm(4)
            && pins.Any(p => p.X >= body.Max.X && Math.Abs(p.Y - body.Center.Y) < Units.FromMm(p.X > body.Max.X ? 3 : 1));

        List<TextSpots> spots = [allSides ? corners : upright ? atRight : aboveAndBelow];
        if (upright) spots.AddRange([atRight, Split(left, body.Center.Y, TextRun.Left, small)]);
        else spots.Add(aboveAndBelow);
        foreach (var (x, run) in new[]
        {
            (body.Center.X, TextRun.Centred), (body.Min.X, TextRun.Right), (body.Max.X, TextRun.Left), (body.Max.X + cornerGap, TextRun.Right),
            (body.Min.X - cornerGap, TextRun.Left),
        })
        {
            spots.Add(Split(x, body.Min.Y - Gap - Line, run, 0));
            spots.Add(Split(x, body.Max.Y + Gap + Line, run, 0));
        }
        if (upright)
        {
            // Beside the ends of the body, where a pin or a wire leaves at the middle of the side.
            foreach (var (x, run) in new[] { (right, TextRun.Right), (left, TextRun.Left) })
            {
                spots.Add(Split(x, body.Min.Y, run, 0));
                spots.Add(Split(x, body.Max.Y, run, 0));
            }
            // Beside the pin at the top or the bottom; the last choice is one text there and the other in its usual place.
            var beside = Units.FromMm(0.6);
            (long X, TextRun Run)[] sides = [(body.Center.X + beside, TextRun.Right), (body.Center.X - beside, TextRun.Left)];
            foreach (var (x, run) in sides)
            {
                spots.Add(Split(x, body.Min.Y - Gap - Line, run, 0));
                spots.Add(Split(x, body.Max.Y + Gap + Line, run, 0));
            }
            // Under the ground symbol at its bottom.
            spots.Add(Split(body.Center.X, bounds.Max.Y + Units.FromMm(2.6) + Line, TextRun.Centred, 0));
            foreach (var (x, run) in sides)
            {
                spots.Add(atRight with { Value = new(new(x, body.Max.Y + Gap), run, Above: false) });
                spots.Add(atRight with { Designator = new(new(x, body.Min.Y - Gap), run, Above: true) });
            }
        }
        return spots;
    }

    // The name above a height and the value below it.
    private static TextSpots Split(long x, long y, TextRun run, long gap) => new(new(new(x, y - gap), run, Above: true), new(new(x, y + gap), run, Above: false));

    private sealed record Surroundings(List<Rect> Areas, List<(Point A, Point B)> Lines)
    {
        // 0 when the texts are clear of everything. Text on text is the hardest to read, then text on a part, then a line
        // through it.
        public double Cost(Rect[] own, List<Rect> texts)
        {
            var cost = 0.0;
            foreach (var r in own)
            {
                foreach (var t in texts) cost += 4 * Shared(r, t);
                foreach (var a in Areas) cost += 2 * Shared(r, a);
                foreach (var (a, b) in Lines) cost += Crosses(r, a, b) ? 1 : 0;
            }
            return cost;
        }

        private static double Shared(Rect a, Rect b)
        {
            if (!a.Overlaps(b)) return 0;
            var width = Math.Min(a.Max.X, b.Max.X) - Math.Max(a.Min.X, b.Min.X);
            var height = Math.Min(a.Max.Y, b.Max.Y) - Math.Max(a.Min.Y, b.Min.Y);
            return 1 + (Units.ToMm(width) * Units.ToMm(height));
        }
    }

    /// <summary>True if a segment passes through a rectangle's inside.</summary>
    internal static bool Crosses(Rect r, Point a, Point b)
    {
        double from = 0, to = 1;
        return Clip(b.X - a.X, r.Min.X - a.X, r.Max.X - a.X) && Clip(b.Y - a.Y, r.Min.Y - a.Y, r.Max.Y - a.Y) && from < to;

        bool Clip(double d, double low, double high)
        {
            if (d == 0) return low < 0 && high > 0;
            var (near, far) = d > 0 ? (low / d, high / d) : (high / d, low / d);
            from = Math.Max(from, near);
            to = Math.Min(to, far);
            return from <= to;
        }
    }
}
