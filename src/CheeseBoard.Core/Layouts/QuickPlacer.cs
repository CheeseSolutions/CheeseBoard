using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A fast greedy placer: puts unplaced parts one by one where their pads end up closest to the pads they connect to,
/// leaving a free row of holes round each part for routing when it can. A starting point for manual work, not an
/// optimizer.
/// </summary>
public static class QuickPlacer
{
    private static readonly Rotation[] Rotations = [Rotation.R0, Rotation.R90, Rotation.R180, Rotation.R270];

    /// <summary>
    /// Finds a spot for every unplaced part that fits; placed parts are not moved. Apply the result with
    /// <see cref="LayoutEdits.SetPlacements"/>.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="layout">The layout's id.</param>
    /// <param name="only">Place only these components; null for every unplaced one.</param>
    /// <returns>The new placements; parts that did not fit are left out.</returns>
    /// <exception cref="ArgumentException">The project has no such layout.</exception>
    public static IReadOnlyDictionary<ComponentId, BoardPlacement> Place(Project project, ElementId layout, IReadOnlySet<ComponentId>? only = null) =>
        Place(project, PlaceableParts.LayoutOf(project, layout), SchematicNetlist.Compute(project), only);

    internal static Dictionary<ComponentId, BoardPlacement> Place(Project project, Layout layout, Netlist netlist, IReadOnlySet<ComponentId>? only)
    {
        var parts = PlaceableParts.Collect(project, layout, netlist);
        var occupied = new HashSet<GridPoint>();
        var bodies = new List<Rect2>();
        var netPads = new Dictionary<string, List<GridPoint>>(StringComparer.Ordinal);
        var strips = layout.Kind == LayoutKind.Stripboard ? new StripLeads(layout) : null;
        // A lead in a wired hole would join whatever the wire carries.
        foreach (var wire in layout.Wires) occupied.UnionWith(wire.Holes);

        void Add(PlaceablePart part, BoardPlacement placement)
        {
            bodies.Add(part.BoundsAt(placement));
            for (var i = 0; i < part.Footprint.Pads.Length; ++i)
            {
                var hole = placement.Apply(part.Footprint.Pads[i].Offset);
                occupied.Add(hole);
                strips?.Add(hole, part.PadNets[i]);
                if (part.PadNets[i] is { } net)
                {
                    if (!netPads.TryGetValue(net, out var list)) netPads[net] = list = [];
                    list.Add(hole);
                }
            }
        }

        foreach (var part in parts)
        {
            if (part.Placement is { } placement) Add(part, placement);
        }

        var result = new Dictionary<ComponentId, BoardPlacement>();
        var todo = parts.Where(p => p.Placement is null && !p.Locked && (only is null || only.Contains(p.Component))).ToList();
        var board = layout.Board;
        var centre = new Vec2((board.Columns - 1) / 2.0, (board.Rows - 1) / 2.0);
        while (todo.Count > 0)
        {
            // Next: the part with most connections to what is placed; ties go to bigger parts, then by designator.
            var next = todo
                .OrderByDescending(p => p.PadNets.Count(n => n is not null && netPads.ContainsKey(n)))
                .ThenByDescending(p => p.Footprint.Pads.Length)
                .First();
            todo.Remove(next);
            var best = FindSpot(board, next, occupied, bodies, netPads, strips, centre, margin: 0.5) ?? FindSpot(board, next, occupied, bodies, netPads, strips, centre, margin: 0);
            if (best is not { } spot) continue;
            result[next.Component] = spot;
            Add(next, spot);
        }
        return result;
    }

    private static BoardPlacement? FindSpot(BoardSpec board, PlaceablePart part, HashSet<GridPoint> occupied, List<Rect2> bodies,
        Dictionary<string, List<GridPoint>> netPads, StripLeads? strips, Vec2 centre, double margin)
    {
        BoardPlacement? best = null;
        var bestScore = double.MaxValue;
        var pads = part.Footprint.Pads;
        foreach (var rotation in Rotations)
        {
            for (var y = 0; y < board.Rows; ++y)
            {
                for (var x = 0; x < board.Columns; ++x)
                {
                    var placement = new BoardPlacement(new(x, y), rotation);
                    var bounds = part.BoundsAt(placement);
                    if (!PlaceableParts.InsideBoard(bounds, board)) continue;
                    var inflated = bounds.Inflate(margin);
                    var free = true;
                    foreach (var b in bodies)
                    {
                        if (b.Inflate(margin).Overlaps(inflated))
                        {
                            free = false;
                            break;
                        }
                    }
                    if (!free) continue;
                    var score = 0.0;
                    for (var i = 0; i < pads.Length && free; ++i)
                    {
                        var hole = placement.Apply(pads[i].Offset);
                        if (occupied.Contains(hole))
                        {
                            free = false;
                        }
                        else if (part.PadNets[i] is { } net && netPads.TryGetValue(net, out var targets))
                        {
                            score += targets.Min(t => strips is null ? GridPoint.Manhattan(t, hole) : StripLeads.Distance(t, hole));
                        }
                    }
                    if (!free) continue;
                    if (strips?.Fit(part, placement) is { } cuts) score += cuts;
                    else if (strips is not null) continue;
                    // A gentle pull to the centre keeps the layout compact; a tiny rotation bias keeps it tidy.
                    score += (bounds.Center - centre).Length * 0.15 + (int)rotation * 0.01;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = placement;
                    }
                }
            }
        }
        return best;
    }

    /// <summary>The leads on a stripboard, to find places where a strip can be cut between any two nets.</summary>
    private sealed class StripLeads(Layout layout)
    {
        private readonly Dictionary<GridPoint, string?> _nets = [];
        private readonly HashSet<GridPoint> _cuts = [.. layout.Wires.OfType<TrackCut>().Select(c => c.Hole)];

        public void Add(GridPoint hole, string? net) => _nets.TryAdd(hole, net);

        // Along a strip costs nothing to speak of, another strip a link.
        public static double Distance(GridPoint a, GridPoint b) => a.Y == b.Y ? Math.Abs(a.X - b.X) * 0.1 : 4 + (Math.Abs(a.Y - b.Y) * 0.3) + (Math.Abs(a.X - b.X) * 0.1);

        /// <summary>What the cuts cost that a part needs at a place; null where there is no hole for one.</summary>
        public double? Fit(PlaceablePart part, BoardPlacement placement)
        {
            var mine = new Dictionary<GridPoint, string?>();
            for (var i = 0; i < part.Footprint.Pads.Length; ++i) mine[placement.Apply(part.Footprint.Pads[i].Offset)] = part.PadNets[i];
            var cost = 0.0;
            foreach (var (hole, net) in mine)
            {
                foreach (var step in (int[])[-1, 1])
                {
                    for (var x = hole.X + step; x >= 0 && x < layout.Board.Columns; x += step)
                    {
                        var at = new GridPoint(x, hole.Y);
                        if (_cuts.Contains(at)) break;
                        if (!mine.TryGetValue(at, out var other) && !_nets.TryGetValue(at, out other)) continue;
                        if (net is not null && net == other) break;
                        if (Math.Abs(x - hole.X) == 1) return null;
                        cost += 1;
                        break;
                    }
                }
            }
            return cost;
        }
    }
}
