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
        var parts = PlaceableParts.Split(PlaceableParts.Collect(project, layout, netlist));
        var occupied = new HashSet<GridPoint>();
        var bodies = new List<Rect2>();
        var netPads = new Dictionary<string, List<GridPoint>>(StringComparer.Ordinal);
        var leads = BoardLeads.For(layout);
        var screws = PlaceableParts.Screws(layout);
        // A lead in a wired hole would join whatever the wire carries.
        foreach (var wire in layout.Wires) occupied.UnionWith(wire.Holes);

        void Add(PlaceablePart part, BoardPlacement placement)
        {
            bodies.Add(part.BoundsAt(placement));
            if (part.Footprint.Overhang is { } shaft) bodies.Add(placement.Apply(shaft));
            leads?.Add(part, placement);
            for (var i = 0; i < part.Footprint.Pads.Length; ++i)
            {
                var hole = placement.Apply(part.Footprint.Pads[i].Offset);
                occupied.Add(hole);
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

        var spots = new Dictionary<PlaceablePart, BoardPlacement>(ReferenceEqualityComparer.Instance);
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
            var best = FindSpot(board, next, occupied, bodies, screws, netPads, leads, centre, Siblings(next), margin: 0.5) ?? FindSpot(board, next, occupied, bodies, screws, netPads, leads, centre, Siblings(next), margin: 0);
            if (best is not { } spot) continue;
            spots[next] = spot;
            Add(next, spot);
        }
        var placed = PlaceableParts.Join(parts, i => spots.TryGetValue(parts[i], out var spot) ? spot : null);
        return placed;

        // The holes of the part's other wires.
        List<GridPoint> Siblings(PlaceablePart part) => part.Lead is null ? [] : [.. spots.Where(s => s.Key.Component == part.Component).Select(s => s.Value.Position)];
    }

    private static BoardPlacement? FindSpot(BoardSpec board, PlaceablePart part, HashSet<GridPoint> occupied, List<Rect2> bodies, MountingHole[] screws,
        Dictionary<string, List<GridPoint>> netPads, BoardLeads? leads, Vec2 centre, List<GridPoint> siblings, double margin)
    {
        BoardPlacement? best = null;
        var bestScore = double.MaxValue;
        var pads = part.Footprint.Pads;
        foreach (var rotation in pads.Length == 1 ? [Rotation.R0] : Rotations)
        {
            for (var y = 0; y < board.Rows; ++y)
            {
                for (var x = 0; x < board.Columns; ++x)
                {
                    var placement = new BoardPlacement(new(x, y), rotation);
                    var bounds = part.BoundsAt(placement);
                    if (!PlaceableParts.InsideBoard(bounds, board) || Array.Exists(screws, s => s.IsUnder(bounds))) continue;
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
                            score += targets.Min(t => leads is null ? GridPoint.Manhattan(t, hole) : leads.Distance(t, hole));
                        }
                    }
                    if (!free) continue;
                    if (leads?.Fit(part, placement) is { } cost) score += cost;
                    else if (leads is not null) continue;
                    // A gentle pull to the centre keeps the layout compact; a tiny rotation bias keeps it tidy.
                    score += (bounds.Center - centre).Length * 0.15 + (int)rotation * 0.01;
                    // An off-board part's wires are easier to keep in order side by side.
                    if (siblings.Count > 0) score += siblings.Min(s => GridPoint.Manhattan(s, new(x, y))) * PlaceableParts.SiblingCost;
                    // A shaft goes out over the nearest edge.
                    if (part.Footprint.Front is { } front) score += PlaceableParts.ToEdge(bounds, board.Outline, rotation.Apply(front)) * PlaceableParts.FrontCost;
                    if (part.Footprint.Overhang is { } shaft) score += bodies.Count(b => b.Overlaps(placement.Apply(shaft))) * PlaceableParts.BlockedShaftCost;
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
}
