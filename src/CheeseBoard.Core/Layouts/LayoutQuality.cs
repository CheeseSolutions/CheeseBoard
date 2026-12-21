using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// How tidy a finished layout is, in numbers people can compare: what the auto layout benchmark and
/// <c>cheeseboard-cli layout</c> report. Independent of the weights <see cref="AutoLayout"/> searches with.
/// </summary>
/// <param name="Unplaced">Parts in the tray.</param>
/// <param name="UnroutedNets">Nets that are not complete.</param>
/// <param name="Wires">Jumpers, links or breadboard wires (manual ones too).</param>
/// <param name="WireLength">Their total length, in holes.</param>
/// <param name="LongestWire">The longest of them, in holes.</param>
/// <param name="OverParts">Wire and part body pairs where the wire runs over the body.</param>
/// <param name="Crossings">Pairs of wires of different nets that cross, seen from above.</param>
/// <param name="TraceLength">The total length of traces (perfboard) or tracks (PCB), in holes.</param>
/// <param name="Columns">The width the parts span, in holes.</param>
/// <param name="Rows">The height the parts span, in holes.</param>
public sealed record LayoutQuality(int Unplaced, int UnroutedNets, int Wires, double WireLength, double LongestWire, int OverParts, int Crossings,
    double TraceLength, int Columns, int Rows)
{
    /// <summary>The length from which a wire counts as long, in holes.</summary>
    public const double LongWire = 10;

    /// <summary>Wires longer than <see cref="LongWire"/>, but for those joining a breadboard's rails.</summary>
    public int LongWires { get; init; }

    /// <summary>Wires that slope: neither along a row nor along a column.</summary>
    public int Sloping { get; init; }

    /// <summary>Measures a layout.</summary>
    public static LayoutQuality Measure(Project project, Layout layout) => Measure(project, layout, SchematicNetlist.Compute(project));

    /// <summary>Measures a layout with the netlist at hand.</summary>
    public static LayoutQuality Measure(Project project, Layout layout, Netlist netlist)
    {
        var analysis = BoardAnalysis.Analyze(project, layout, netlist);
        var jumpers = layout.Wires.OfType<Jumper>().Where(j => j.A != j.B).ToList();
        var traces = layout.Wires.Sum(w => w switch
        {
            Trace t => t.Length,
            PcbTrack t => t.Length,
            _ => 0,
        });
        var over = jumpers.Sum(j => analysis.Placed.Count(p => p.Bodies.Any(b => Crosses(j, b))));

        // The net of a wire is the net at either end; wires of one net may cross.
        string? NetOf(Jumper j) => analysis.NetsAt(j.A).FirstOrDefault() ?? analysis.NetsAt(j.B).FirstOrDefault();
        var nets = jumpers.Select(NetOf).ToList();
        var crossings = 0;
        for (var i = 0; i < jumpers.Count; ++i)
        {
            for (var k = i + 1; k < jumpers.Count; ++k)
            {
                if ((nets[i] is null || nets[i] != nets[k]) && Cross(jumpers[i].A, jumpers[i].B, jumpers[k].A, jumpers[k].B)) ++crossings;
            }
        }

        Rect2? span = null;
        foreach (var part in analysis.Placed.Where(p => !p.Footprint.IsWires))
        {
            var b = part.Placement.Apply(part.Footprint.Bounds);
            span = span is { } s ? s.Union(b) : b;
        }
        var (columns, rows) = span is { } a ? ((int)Math.Round(a.Width), (int)Math.Round(a.Height)) : (0, 0);
        return new(analysis.Unplaced.Length, analysis.Nets.Count(n => !n.IsComplete), jumpers.Count, jumpers.Sum(j => j.Length),
            jumpers.Count == 0 ? 0 : jumpers.Max(j => j.Length), over, crossings, traces, columns, rows)
        {
            // A wire from rail to rail joins them at the end of a breadboard, where it is in nobody's way.
            LongWires = jumpers.Count(j => j.Length > LongWire && !(layout.Kind == LayoutKind.Breadboard && Breadboard.IsRail(j.A.Y) && Breadboard.IsRail(j.B.Y))),
            Sloping = jumpers.Count(j => j.A.X != j.B.X && j.A.Y != j.B.Y),
        };
    }

    /// <summary>One line for people.</summary>
    public string Summary =>
        $"{UnroutedNets} unrouted, {Unplaced} unplaced, {Wires} wires ({WireLength:0} holes, longest {LongestWire:0.0}, {LongWires} long, {Sloping} sloping), {OverParts} over parts, {Crossings} crossings, traces {TraceLength:0}, parts span {Columns}x{Rows}";

    /// <inheritdoc/>
    public override string ToString() => Summary;

    /// <summary>True if a wire runs over a body (its ends may touch the edge).</summary>
    public static bool Crosses(Jumper wire, Rect2 body)
    {
        var inner = body.Inflate(-0.2);
        var steps = (int)Math.Ceiling(wire.Length * 4);
        for (var i = 1; i < steps; ++i)
        {
            var t = (double)i / steps;
            var (x, y) = (wire.A.X + (wire.B.X - wire.A.X) * t, wire.A.Y + (wire.B.Y - wire.A.Y) * t);
            if (x > inner.Min.X && x < inner.Max.X && y > inner.Min.Y && y < inner.Max.Y) return true;
        }
        return false;
    }

    /// <summary>True if the open segments ab and cd properly cross (shared ends do not count).</summary>
    internal static bool Cross(GridPoint a, GridPoint b, GridPoint c, GridPoint d)
    {
        if (a == c || a == d || b == c || b == d) return false;
        var d1 = Orient(c, d, a);
        var d2 = Orient(c, d, b);
        var d3 = Orient(a, b, c);
        var d4 = Orient(a, b, d);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    private static long Orient(GridPoint a, GridPoint b, GridPoint c) =>
        ((long)(b.X - a.X) * (c.Y - a.Y)) - ((long)(b.Y - a.Y) * (c.X - a.X));
}
