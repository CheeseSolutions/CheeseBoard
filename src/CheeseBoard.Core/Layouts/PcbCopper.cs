using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A piece of a PCB's copper, in millimetres from the first hole: a line with round ends (a track's segment; a point for a
/// round pad or via), or a square pad.
/// </summary>
/// <param name="Layer">Its layer; null goes through both.</param>
/// <param name="Radius">Half the width.</param>
/// <param name="Drill">The hole's diameter, 0 for a track.</param>
/// <param name="Wire">The track, via or link it belongs to.</param>
/// <param name="Pad">The lead it is for.</param>
public sealed record CopperItem(CopperLayer? Layer, Vec2 A, Vec2 B, double Radius, bool IsSquare, double Drill, ElementId? Wire, PlacedPad? Pad)
{
    public bool IsOn(CopperLayer layer) => Layer is null || Layer == layer;

    /// <summary>The distance between the edges of two pieces; 0 or less where they touch.</summary>
    public double Gap(CopperItem other)
    {
        if (!IsSquare && !other.IsSquare) return Segments(A, B, other.A, other.B) - Radius - other.Radius;
        if (IsSquare && other.IsSquare)
        {
            var d = other.A - A;
            var (x, y) = (Math.Max(0, Math.Abs(d.X) - Radius - other.Radius), Math.Max(0, Math.Abs(d.Y) - Radius - other.Radius));
            return Math.Sqrt((x * x) + (y * y));
        }
        var (square, line) = IsSquare ? (this, other) : (other, this);
        return square.ToSquare(line.A, line.B) - line.Radius;
    }

    /// <summary>The distance of a position from the piece's edge (negative inside).</summary>
    public double DistanceTo(Vec2 at) => IsSquare ? ToSquare(at, at) : Segments(A, B, at, at) - Radius;

    /// <summary>The distance of a line from the piece's edge.</summary>
    public double DistanceTo(Vec2 from, Vec2 to) => IsSquare ? ToSquare(from, to) : Segments(A, B, from, to) - Radius;

    private double ToSquare(Vec2 a, Vec2 b)
    {
        // The line as seen from the square's middle; clipped against it, then by its corners and ends.
        var (p, q) = (a - A, b - A);
        var (from, to) = (0.0, 1.0);
        var d = q - p;
        foreach (var (start, step) in ((double, double)[])[(p.X, d.X), (p.Y, d.Y)])
        {
            if (Math.Abs(step) < 1e-12)
            {
                if (Math.Abs(start) > Radius) to = -1;
                continue;
            }
            var (t0, t1) = ((-Radius - start) / step, (Radius - start) / step);
            (from, to) = (Math.Max(from, Math.Min(t0, t1)), Math.Min(to, Math.Max(t0, t1)));
        }
        if (from <= to) return 0;
        var best = Math.Min(Outside(p), Outside(q));
        foreach (var corner in (Vec2[])[new(-Radius, -Radius), new(Radius, -Radius), new(Radius, Radius), new(-Radius, Radius)]) best = Math.Min(best, ToSegment(corner, p, q));
        return best;

        double Outside(Vec2 v) => new Vec2(Math.Max(0, Math.Abs(v.X) - Radius), Math.Max(0, Math.Abs(v.Y) - Radius)).Length;
    }

    internal static double ToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var d = b - a;
        var length = (d.X * d.X) + (d.Y * d.Y);
        var t = length < 1e-18 ? 0 : Math.Clamp((((p.X - a.X) * d.X) + ((p.Y - a.Y) * d.Y)) / length, 0, 1);
        return (a + (d * t) - p).Length;
    }

    internal static double Segments(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
    {
        if (a != b && c != d)
        {
            static double Side(Vec2 o, Vec2 p, Vec2 q) => ((p.X - o.X) * (q.Y - o.Y)) - ((p.Y - o.Y) * (q.X - o.X));
            if (Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0) return 0;
        }
        return Math.Min(Math.Min(ToSegment(a, c, d), ToSegment(b, c, d)), Math.Min(ToSegment(c, a, b), ToSegment(d, a, b)));
    }
}

/// <summary>
/// All copper of a PCB layout, and what it joins: pads, tracks, vias and links by touching each other, and the fills of the
/// layers through whatever is left of them between the rest.
/// </summary>
public sealed class PcbCopper
{
    // Fills are followed on a raster of this step (mm); necks thinner than about twice that do not count as a connection.
    private const double Cell = 0.2;

    private readonly UnionFind<int> _joined = new();
    private readonly Dictionary<int, HashSet<string>> _nets = [];

    private PcbCopper(Layout layout, List<CopperItem> items) => (Layout, Items) = (layout, items);

    public Layout Layout { get; }

    public PcbRules Rules => Layout.PcbRules;

    public IReadOnlyList<CopperItem> Items { get; }

    /// <summary>The screws' heads: rings no copper goes under, on either side (<see cref="CopperItem.Drill"/> is the hole).</summary>
    public IReadOnlyList<CopperItem> Screws { get; private set; } = [];

    /// <summary>The group of connected copper an item is in.</summary>
    public int Group(int item) => _joined.Find(item);

    /// <summary>The nets of a group, by the leads in it (several: a short).</summary>
    public IReadOnlySet<string> NetsOf(int group) => _nets.TryGetValue(group, out var nets) ? nets : System.Collections.Immutable.ImmutableHashSet<string>.Empty;

    /// <summary>The items of each group.</summary>
    public IEnumerable<IReadOnlyList<int>> Groups => _joined.Groups();

    /// <summary>The item at a position (mm) on a layer, or null.</summary>
    public int? At(Vec2 at, CopperLayer? layer = null)
    {
        for (var i = Items.Count - 1; i >= 0; --i)
        {
            if ((layer is not { } l || Items[i].IsOn(l)) && Items[i].DistanceTo(at) <= 0.1) return i;
        }
        return null;
    }

    /// <summary>The copper of a layout with the nets of its leads.</summary>
    public static PcbCopper Build(Layout layout, IEnumerable<PlacedPart> placed, Func<PlacedPad, string?> netOf)
    {
        var rules = layout.PcbRules;
        var items = new List<CopperItem>();
        var copper = new PcbCopper(layout, items);
        int Add(CopperItem item)
        {
            copper._joined.Add(items.Count);
            items.Add(item);
            return items.Count - 1;
        }
        static Vec2 Mm(Point p) => new(Units.ToMm(p.X), Units.ToMm(p.Y));
        static Vec2 Hole(GridPoint h) => Mm(h.ToPoint(Units.StandardPitch));

        copper.Screws = [.. layout.Wires.OfType<MountingHole>().Select(s => new CopperItem(null, Hole(s.At), Hole(s.At), s.Head / 2, false, s.Drill, s.Id, null))];
        var itemNets = new Dictionary<int, string>();
        foreach (var part in placed)
        {
            var drill = Units.ToMm(PcbRules.DrillOf(part.Footprint));
            var byName = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pad in part.Pads)
            {
                var at = Hole(pad.Hole);
                var i = Add(new(null, at, at, (drill / 2) + Units.ToMm(rules.PadRing), pad.Pad.Shape == PadShape.Square, drill, null, pad));
                if (netOf(pad) is { } net) itemNets[i] = net;
                if (!byName.TryAdd(pad.Pad.Name, i)) copper._joined.Union(byName[pad.Pad.Name], i);
            }
        }
        foreach (var wire in layout.Wires)
        {
            switch (wire)
            {
                case PcbTrack track:
                    int? before = null;
                    foreach (var (a, b) in track.Segments)
                    {
                        var i = Add(new(track.Layer, Mm(a), Mm(b), Units.ToMm(track.Width) / 2, false, 0, track.Id, null));
                        if (before is { } previous) copper._joined.Union(previous, i);
                        before = i;
                    }
                    break;
                case Via via:
                    Add(new(null, Mm(via.At), Mm(via.At), Units.ToMm(rules.ViaDiameter) / 2, false, Units.ToMm(rules.ViaDrill), via.Id, null));
                    break;
                case Jumper link:
                    const double wireDrill = 0.8;
                    var radius = (wireDrill / 2) + Units.ToMm(rules.PadRing);
                    var (from, to) = (Add(new(null, Hole(link.A), Hole(link.A), radius, false, wireDrill, link.Id, null)), Add(new(null, Hole(link.B), Hole(link.B), radius, false, wireDrill, link.Id, null)));
                    copper._joined.Union(from, to);
                    break;
            }
        }
        foreach (var (i, j, _) in copper.Near(0)) copper._joined.Union(i, j);
        copper.FindNets(itemNets);
        foreach (var layer in rules.CopperLayers)
        {
            if (rules.Pour(layer) is { } net) copper.JoinPour(layer, net);
        }
        copper.FindNets(itemNets);
        return copper;
    }

    /// <summary>Pairs of items on a common layer whose edges are no further apart than a distance (mm).</summary>
    public IEnumerable<(int A, int B, double Gap)> Near(double distance)
    {
        for (var i = 0; i < Items.Count; ++i)
        {
            var a = Items[i];
            var (x0, x1) = (Math.Min(a.A.X, a.B.X) - a.Radius - distance, Math.Max(a.A.X, a.B.X) + a.Radius + distance);
            var (y0, y1) = (Math.Min(a.A.Y, a.B.Y) - a.Radius - distance, Math.Max(a.A.Y, a.B.Y) + a.Radius + distance);
            for (var j = i + 1; j < Items.Count; ++j)
            {
                var b = Items[j];
                if (a.Layer is { } la && b.Layer is { } lb && la != lb) continue;
                if (Math.Max(b.A.X, b.B.X) + b.Radius < x0 || Math.Min(b.A.X, b.B.X) - b.Radius > x1 || Math.Max(b.A.Y, b.B.Y) + b.Radius < y0 || Math.Min(b.A.Y, b.B.Y) - b.Radius > y1) continue;
                if (a.Gap(b) is var gap && gap <= distance) yield return (i, j, gap);
            }
        }
    }

    private void FindNets(Dictionary<int, string> itemNets)
    {
        _nets.Clear();
        foreach (var (i, net) in itemNets)
        {
            if (!_nets.TryGetValue(Group(i), out var nets)) _nets[Group(i)] = nets = new(StringComparer.Ordinal);
            nets.Add(net);
        }
    }

    // What is left of a filled layer falls into areas; each joins the net's copper that lies in it.
    private void JoinPour(CopperLayer layer, string net)
    {
        var edge = Units.ToMm(PcbRules.EdgeClearance);
        var pitch = Units.ToMm(Units.StandardPitch);
        var (left, top) = ((-pitch / 2) + edge, (-pitch / 2) + edge);
        var (columns, rows) = ((int)(((Layout.Board.Columns * pitch) - (2 * edge)) / Cell), (int)(((Layout.Board.Rows * pitch) - (2 * edge)) / Cell));
        if (columns < 1 || rows < 1) return;
        var area = new int[columns * rows];
        void Cells(CopperItem item, double reach, Action<int> each)
        {
            var r = item.Radius + reach;
            var (x0, x1) = (Math.Max(0, (int)((Math.Min(item.A.X, item.B.X) - r - left) / Cell)), Math.Min(columns - 1, (int)((Math.Max(item.A.X, item.B.X) + r - left) / Cell)));
            var (y0, y1) = (Math.Max(0, (int)((Math.Min(item.A.Y, item.B.Y) - r - top) / Cell)), Math.Min(rows - 1, (int)((Math.Max(item.A.Y, item.B.Y) + r - top) / Cell)));
            for (var y = y0; y <= y1; ++y)
            {
                for (var x = x0; x <= x1; ++x)
                {
                    if (item.DistanceTo(new(left + ((x + 0.5) * Cell), top + ((y + 0.5) * Cell))) <= reach) each((y * columns) + x);
                }
            }
        }
        var keep = Units.ToMm(Rules.Clearance) + (Cell / 2);
        var mine = new List<int>();
        for (var i = 0; i < Items.Count; ++i)
        {
            if (!Items[i].IsOn(layer)) continue;
            if (NetsOf(Group(i)).Contains(net)) mine.Add(i);
            else Cells(Items[i], keep, c => area[c] = -1);
        }
        foreach (var screw in Screws) Cells(screw, Cell / 2, c => area[c] = -1);
        var areas = 0;
        var open = new Stack<int>();
        for (var start = 0; start < area.Length; ++start)
        {
            if (area[start] != 0) continue;
            area[start] = ++areas;
            open.Push(start);
            while (open.TryPop(out var c))
            {
                var (x, y) = (c % columns, c / columns);
                if (x > 0) Reach(c - 1);
                if (x < columns - 1) Reach(c + 1);
                if (y > 0) Reach(c - columns);
                if (y < rows - 1) Reach(c + columns);
            }
        }
        void Reach(int c)
        {
            if (area[c] != 0) return;
            area[c] = areas;
            open.Push(c);
        }
        var first = new Dictionary<int, int>();
        foreach (var i in mine)
        {
            // A pad reaches the fill over its spokes: straight up, down, left or right.
            var item = Items[i];
            var spokes = item.Pad is null && item.Drill == 0 ? null : (CopperItem[])
            [
                item with { A = item.A - new Vec2(item.Radius + SpokeReach, 0), B = item.A + new Vec2(item.Radius + SpokeReach, 0), Radius = Cell / 2, IsSquare = false },
                item with { A = item.A - new Vec2(0, item.Radius + SpokeReach), B = item.A + new Vec2(0, item.Radius + SpokeReach), Radius = Cell / 2, IsSquare = false },
            ];
            foreach (var shape in spokes ?? [item])
            {
                Cells(shape, 0, c =>
                {
                    // Only the fill counts, not the gap round the pad.
                    if (area[c] < 0 || (spokes is not null && item.DistanceTo(new(left + (((c % columns) + 0.5) * Cell), top + (((c / columns) + 0.5) * Cell))) < Units.ToMm(PcbRules.ThermalGap))) return;
                    if (!first.TryAdd(area[c], i)) _joined.Union(first[area[c]], i);
                });
            }
        }
    }

    // A little past the gap.
    private static double SpokeReach => Units.ToMm(PcbRules.ThermalGap) + (2 * Cell);
}
