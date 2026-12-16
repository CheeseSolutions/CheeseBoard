using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>A component that can go on a layout's board: its footprint, the net of each pad, and where it is now.</summary>
/// <param name="PadNets">The net of each pad of <see cref="Footprint"/>, in pad order; null for a pad on no net.</param>
internal sealed record PlaceablePart(ComponentId Component, string Designator, Footprint Footprint, ImmutableArray<string?> PadNets, BoardPlacement? Placement, bool Locked)
{
    /// <summary>The body and pads at a placement, in board holes.</summary>
    public Rect2 BoundsAt(BoardPlacement placement) => placement.Apply(Footprint.Bounds);

    /// <summary>The holes under the body at a placement (not just at its edge): nothing else goes in them.</summary>
    public IEnumerable<GridPoint> Covered(BoardPlacement placement)
    {
        var body = placement.Apply(Footprint.Body);
        for (var y = (int)Math.Floor(body.Min.Y) + 1; y < body.Max.Y; ++y)
        {
            for (var x = (int)Math.Floor(body.Min.X) + 1; x < body.Max.X; ++x) yield return new(x, y);
        }
    }
}

/// <summary>The data the placers share: which components can be placed and how their pads map to nets.</summary>
internal static class PlaceableParts
{
    /// <summary>Every schematic component with a part and a known footprint, in designator order.</summary>
    public static List<PlaceablePart> Collect(Project project, Layout layout, Netlist netlist)
    {
        var pinToNet = new Dictionary<PinRef, string>();
        foreach (var net in netlist.Nets)
        {
            foreach (var pin in net.Pins) pinToNet.TryAdd(pin, net.Name);
        }
        var result = new List<PlaceablePart>();
        foreach (var c in project.Schematic.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance))
        {
            if (project.FindPart(c.PartId) is not { } part || BoardAnalysis.FootprintOf(project, layout, c) is not { } footprint) continue;
            var byPad = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pin in part.Symbol.Pins)
            {
                if (!pinToNet.TryGetValue(new(c.Id, pin.Number), out var net)) continue;
                foreach (var pad in footprint.PadsFor(pin.Number, pin.Name)) byPad.TryAdd(pad.Name, net);
            }
            var lp = layout.Find(c.Id);
            result.Add(new(c.Id, c.Designator, footprint, [.. footprint.Pads.Select(p => byPad.GetValueOrDefault(p.Name))], lp?.Placement, lp?.Locked ?? false));
        }
        return result;
    }

    /// <summary>True if the rectangle lies on the board (its edge is half a pitch round the outer holes).</summary>
    public static bool InsideBoard(Rect2 r, BoardSpec board) =>
        r.Min.X >= -0.5 - 1e-9 && r.Min.Y >= -0.5 - 1e-9 && r.Max.X <= board.Columns - 0.5 + 1e-9 && r.Max.Y <= board.Rows - 0.5 + 1e-9;

    /// <summary>The screw holes parts have to keep clear of.</summary>
    public static MountingHole[] Screws(Layout layout) => [.. layout.Wires.OfType<MountingHole>()];

    /// <summary>The layout of a project by id.</summary>
    /// <exception cref="ArgumentException">The project has no such layout.</exception>
    public static Layout LayoutOf(Project project, ElementId layout) =>
        project.FindLayout(layout) ?? throw new ArgumentException($"the project has no layout {layout}", nameof(layout));
}
