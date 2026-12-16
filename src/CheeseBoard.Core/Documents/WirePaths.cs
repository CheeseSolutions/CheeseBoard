using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Documents;

/// <summary>
/// The path of a drawn wire between two points. An L that ran over another part's pins would join them without a word,
/// so the path goes round pins, labels, supplies, wire ends and bodies when it can.
/// </summary>
public static class WirePaths
{
    private const double JoinCost = 100;
    private const double BodyCost = 20;
    private const double NearCost = 3;
    private const double BendCost = 2;

    // How far outside the two ends a detour may go, in grid steps.
    private const int Detour = 8;

    /// <summary>The plain L between two points, with its corner.</summary>
    public static ImmutableArray<Point> Corner(Point start, Point end, bool horizontalFirst) =>
        Simplify([start, horizontalFirst ? new(end.X, start.Y) : new(start.X, end.Y), end]);

    /// <summary>
    /// The points of a wire from start to end: the preferred L when nothing is in its way, else the other L or a path with
    /// three legs that touches the least.
    /// </summary>
    public static ImmutableArray<Point> Find(Project project, Point start, Point end, bool horizontalFirst, long grid = Units.SchematicGrid)
    {
        var obstacles = new Obstacles(project, start, end, grid);
        var best = Corner(start, end, horizontalFirst);
        var blocked = obstacles.Cost(best);
        if (blocked == 0) return best;
        var bestCost = blocked + obstacles.Near(best) + Shape(best, grid);

        void Try(ImmutableArray<Point> path)
        {
            var shape = Shape(path, grid);
            if (shape >= bestCost) return;
            var cost = shape + obstacles.Cost(path) + obstacles.Near(path);
            if (cost < bestCost - 1e-9) (best, bestCost) = (path, cost);
        }

        Try(Corner(start, end, !horizontalFirst));
        for (var x = Math.Min(start.X, end.X) - Detour * grid; x <= Math.Max(start.X, end.X) + Detour * grid; x += grid)
        {
            Try(Simplify([start, new(x, start.Y), new(x, end.Y), end]));
        }
        for (var y = Math.Min(start.Y, end.Y) - Detour * grid; y <= Math.Max(start.Y, end.Y) + Detour * grid; y += grid)
        {
            Try(Simplify([start, new(start.X, y), new(end.X, y), end]));
        }
        return best;
    }

    private static double Shape(ImmutableArray<Point> path, long grid)
    {
        var length = 0.0;
        for (var i = 1; i < path.Length; ++i) length += Point.Distance(path[i - 1], path[i]);
        return (path.Length - 2) * BendCost + length / grid * 0.1;
    }

    // Without repeated points and points in the middle of a straight run. A path that doubles back keeps its turn.
    private static ImmutableArray<Point> Simplify(ReadOnlySpan<Point> points)
    {
        var result = ImmutableArray.CreateBuilder<Point>();
        foreach (var p in points)
        {
            if (result.Count > 0 && result[^1] == p) continue;
            if (result.Count > 1 && SchematicNetlist.OnSegment(result[^1], result[^2], p)) result[^1] = p;
            else result.Add(p);
        }
        return result.ToImmutable();
    }

    private sealed class Obstacles
    {
        private readonly List<Point> _joins = [];
        private readonly List<Rect> _bodies = [];
        private readonly List<Rect> _rooms = [];
        private readonly ImmutableArray<Wire> _wires;

        public Obstacles(Project project, Point start, Point end, long grid)
        {
            var s = project.Schematic;
            _wires = s.Wires;
            foreach (var c in s.Components)
            {
                if (project.FindPart(c.PartId) is not { } part) continue;
                _bodies.Add(c.Placement.Apply(part.Symbol.Body));
                _joins.AddRange(SchematicGeometry.PinEnds(project, c).Select(e => e.At));
            }
            _joins.AddRange(s.Labels.Select(l => l.Position));
            _joins.AddRange(s.Ports.Select(p => p.Position));
            foreach (var w in s.Wires)
            {
                _joins.Add(w.A);
                _joins.Add(w.B);
            }
            _joins.RemoveAll(p => p == start || p == end);
            _rooms.AddRange(_bodies.Select(b => b.Inflate(grid)).Where(b => !b.Contains(start) && !b.Contains(end)));
        }

        /// <summary>What running right beside a part costs: only a detour keeps clear of it.</summary>
        public double Near(ImmutableArray<Point> path) =>
            _rooms.Count(r => Enumerable.Range(1, path.Length - 1).Any(i => Crosses(r, path[i - 1], path[i]))) * NearCost;

        public double Cost(ImmutableArray<Point> path)
        {
            var cost = 0.0;
            for (var i = 1; i < path.Length; ++i)
            {
                var (a, b) = (path[i - 1], path[i]);
                foreach (var p in _joins)
                {
                    if (SchematicNetlist.OnSegment(p, a, b)) cost += JoinCost;
                }
                foreach (var body in _bodies)
                {
                    if (Crosses(body, a, b)) cost += BodyCost;
                }
                // A corner on another wire joins it.
                if (i < path.Length - 1 && _wires.Any(w => SchematicNetlist.OnSegment(b, w.A, w.B))) cost += JoinCost;
            }
            return cost;
        }

        // Through the inside of the body, for a segment along an axis; along its edge is fine.
        private static bool Crosses(Rect r, Point a, Point b) =>
            Math.Max(a.X, b.X) > r.Min.X && Math.Min(a.X, b.X) < r.Max.X && Math.Max(a.Y, b.Y) > r.Min.Y && Math.Min(a.Y, b.Y) < r.Max.Y;
    }
}
