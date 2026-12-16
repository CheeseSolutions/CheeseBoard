using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// The autorouter for stripboards (through <see cref="Autorouter"/>). A net runs along the strips its leads are on and
/// changes strips by wire links; where two nets share a strip, it is cut between them. A hole belongs to a net once it needs
/// it, and the search keeps one free hole between two nets on a strip: that is where the cut goes. Nets are routed one
/// after another, in several orders, and the best result is kept.
/// </summary>
internal static class StripRouter
{
    private const int Free = -1;
    private const int Cut = -2;

    // Below this, each number is a lead or wire on no single net: nothing may join it.
    private const int Foreign = -3;

    // Costs in the currency of links: a hole of strip is nearly free, but not to others who want it.
    private const double StripCost = 0.15;
    private const double LinkCost = 10;
    private const double LinkLengthCost = 0.3;
    private const double OverBodyCost = 2;
    private const double CutCost = 3;
    private const int LongestLink = 24;

    public static AutorouteResult Route(Project project, Layout layout, Netlist netlist, AutorouteOptions options, CancellationToken cancel)
    {
        var start = options.RipUpAutoWires ? Autorouter.RipUp(project, layout, netlist, options.Nets) : layout;
        var kept = start.Wires.Where(w => w.Origin == WireOrigin.Auto).ToImmutableArray();
        var context = new Context(project, start, netlist, options.AllowJumpers);
        var targets = context.Nets.Where(n => options.Nets?.Contains(n) != false).ToList();
        var rng = new Random(options.Seed);
        Attempt? best = null;
        var (order, attempts, tried) = (targets, 0, new HashSet<string>(StringComparer.Ordinal));
        for (var i = 0; i < Math.Max(1, options.Attempts); ++i)
        {
            cancel.ThrowIfCancellationRequested();
            if (tried.Add(string.Join('\u0001', order)))
            {
                var attempt = context.Run(order, cancel);
                ++attempts;
                if (best is null || (attempt.Failed.Count, attempt.Cost).CompareTo((best.Failed.Count, best.Cost)) < 0) best = attempt;
                if (best.Failed.Count == 0 && attempts >= Math.Min(6, options.Attempts)) break;
                if (attempt.Failed.Count > 0)
                {
                    var first = attempt.Failed.ToHashSet(StringComparer.Ordinal);
                    order = [.. attempt.Failed, .. order.Where(n => !first.Contains(n))];
                    continue;
                }
            }
            order = [.. order.OrderBy(_ => rng.Next())];
        }
        var failed = best!.Failed.ToHashSet(StringComparer.Ordinal);
        return new([.. kept, .. best.Wires], [.. targets.Where(t => !failed.Contains(t))], [.. best.Failed], best.Wires.Count(w => w is Jumper), attempts);
    }

    private sealed record Attempt(List<BoardWire> Wires, List<string> Failed, double Cost);

    private sealed class Context
    {
        private readonly int _cols, _rows;
        private readonly bool _links;
        private readonly int[] _owner;
        private readonly int[] _parent;
        // A lead or a body is there: no link can be put in.
        private readonly bool[] _taken;
        private readonly bool[] _body;
        // Links there are, by direction: two in line would lie on each other.
        private readonly bool[] _across, _along;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
        private readonly Dictionary<int, List<int>> _pads = [];
        private readonly HashSet<int> _hopeless = [];

        public Context(Project project, Layout layout, Netlist netlist, bool links)
        {
            (_cols, _rows, _links) = (layout.Board.Columns, layout.Board.Rows, links);
            var n = _cols * _rows;
            (_owner, _parent) = (new int[n], [.. Enumerable.Range(0, n)]);
            (_taken, _body, _across, _along) = (new bool[n], new bool[n], new bool[n], new bool[n]);
            Array.Fill(_owner, Free);
            foreach (var net in netlist.Nets) _index.TryAdd(net.Name, _index.Count);
            var parts = PlaceableParts.Collect(project, layout, netlist).Where(p => p.Placement is not null).ToList();

            // What is soldered together without the strips: leads of one name in a part, and the wires there are.
            var nets = new Dictionary<int, HashSet<int>>();
            foreach (var part in parts)
            {
                var at = part.Placement!.Value;
                var byName = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < part.Footprint.Pads.Length; ++i)
                {
                    var hole = at.Apply(part.Footprint.Pads[i].Offset);
                    if (!layout.Board.Contains(hole)) continue;
                    var h = Index(hole);
                    _taken[h] = true;
                    if (!byName.TryAdd(part.Footprint.Pads[i].Name, h)) Union(_parent, byName[part.Footprint.Pads[i].Name], h);
                    if (!nets.TryGetValue(h, out var here)) nets[h] = here = [];
                    if (part.PadNets[i] is not { } name || !_index.TryGetValue(name, out var net)) continue;
                    here.Add(net);
                    if (!_pads.TryGetValue(net, out var pads)) _pads[net] = pads = [];
                    pads.Add(h);
                }
                var body = at.Apply(part.Footprint.Body);
                for (var y = Math.Max(0, (int)Math.Ceiling(body.Min.Y)); y <= Math.Min(_rows - 1, (int)Math.Floor(body.Max.Y)); ++y)
                {
                    for (var x = Math.Max(0, (int)Math.Ceiling(body.Min.X)); x <= Math.Min(_cols - 1, (int)Math.Floor(body.Max.X)); ++x)
                    {
                        if (x > body.Min.X && x < body.Max.X && y > body.Min.Y && y < body.Max.Y) _taken[(y * _cols) + x] = _body[(y * _cols) + x] = true;
                    }
                }
            }
            foreach (var wire in layout.Wires)
            {
                var holes = wire.Holes.Where(layout.Board.Contains).Select(Index).ToList();
                if (wire is TrackCut)
                {
                    foreach (var h in holes) _owner[h] = Cut;
                    continue;
                }
                foreach (var h in holes)
                {
                    _taken[h] = true;
                    nets.TryAdd(h, []);
                    Union(_parent, holes[0], h);
                }
                if (wire is Jumper { } link) Cover(Index(link.A), Index(link.B), _across, _along);
            }

            // Each group's net. A wire between two strips belongs to the net it is next to on them.
            var groups = nets.Keys.Where(h => _owner[h] != Cut).GroupBy(h => Find(_parent, h)).Select(g => g.ToList()).ToList();
            var waiting = new List<List<int>>();
            var foreign = Foreign;
            foreach (var group in groups)
            {
                var owners = group.SelectMany(h => nets[h]).Distinct().ToList();
                // Until it is known whose: nobody's.
                var owner = owners.Count == 1 ? owners[0] : --foreign;
                foreach (var h in group) _owner[h] = owner;
                // Two nets soldered together, or in one hole: no routing helps them.
                if (owners.Count > 1) _hopeless.UnionWith(owners);
                if (owners.Count == 0 && !group.Any(h => parts.Any(p => p.Footprint.Pads.Any(o => layout.Board.Contains(p.Placement!.Value.Apply(o.Offset)) && Index(p.Placement!.Value.Apply(o.Offset)) == h)))) waiting.Add(group);
            }
            for (var again = true; again;)
            {
                again = false;
                foreach (var group in waiting.ToList())
                {
                    var near = group.SelectMany(h => (int?[])[Neighbour(h, -1), Neighbour(h, 1)]).OfType<int>().Where(o => o >= 0).Distinct().ToList();
                    if (near.Count != 1) continue;
                    foreach (var h in group) _owner[h] = near[0];
                    waiting.Remove(group);
                    again = true;
                }
            }
            for (var i = 0; i + 1 < n; ++i)
            {
                // Neighbours on a strip with no hole between them for a cut.
                if (i % _cols == _cols - 1 || _owner[i] == _owner[i + 1] || _owner[i] is Free or Cut || _owner[i + 1] is Free or Cut) continue;
                if (_owner[i] >= 0 && _owner[i + 1] >= 0) _hopeless.UnionWith([_owner[i], _owner[i + 1]]);
            }
            Nets = [.. netlist.Nets.Select(net => net.Name).Where(name => _pads.ContainsKey(_index[name]))
                .OrderBy(name => Spread(_pads[_index[name]])).ThenBy(name => name, StringComparer.Ordinal)];
        }

        /// <summary>The nets with leads on the board, the closest together first.</summary>
        public List<string> Nets { get; }

        private int Spread(List<int> pads) => pads.Max(p => p / _cols) - pads.Min(p => p / _cols);

        // Whose the nearest used hole along the strip is, up to a cut.
        private int? Neighbour(int hole, int step)
        {
            for (var x = (hole % _cols) + step; x >= 0 && x < _cols; x += step)
            {
                var owner = _owner[(hole / _cols * _cols) + x];
                if (owner == Cut) return null;
                if (owner != Free) return owner;
            }
            return null;
        }

        private int Index(GridPoint p) => (p.Y * _cols) + p.X;

        private GridPoint Hole(int i) => new(i % _cols, i / _cols);

        private void Cover(int a, int b, bool[] across, bool[] along)
        {
            var (p, q) = (Hole(a), Hole(b));
            if (p.X != q.X && p.Y != q.Y) return;
            foreach (var h in GridPoint.Line(p, q)) (p.Y == q.Y ? along : across)[Index(h)] = true;
        }

        public Attempt Run(IReadOnlyList<string> order, CancellationToken cancel)
        {
            var (owner, parent, taken) = ((int[])_owner.Clone(), (int[])_parent.Clone(), (bool[])_taken.Clone());
            var (across, along) = ((bool[])_across.Clone(), (bool[])_along.Clone());
            var (wires, failed, cost) = (new List<BoardWire>(), new List<string>(), 0.0);
            foreach (var name in order)
            {
                cancel.ThrowIfCancellationRequested();
                var net = _index[name];
                var pads = _pads[net];
                var ok = !_hopeless.Contains(net);
                while (pads.Any(p => Find(parent, p) != Find(parent, pads[0])))
                {
                    if (Search(net, Find(parent, pads[0]), owner, parent, taken, across, along) is not var (path, price))
                    {
                        ok = false;
                        break;
                    }
                    cost += price;
                    for (var i = 0; i < path.Count; ++i)
                    {
                        owner[path[i].Hole] = net;
                        if (i == 0) continue;
                        Union(parent, path[0].Hole, path[i].Hole);
                        if (!path[i].ByLink) continue;
                        var (a, b) = (path[i - 1].Hole, path[i].Hole);
                        wires.Add(new Jumper(ElementId.New(), Hole(a), Hole(b), WireOrigin.Auto));
                        taken[a] = taken[b] = true;
                        Cover(a, b, across, along);
                    }
                }
                if (!ok) failed.Add(name);
            }
            foreach (var cut in Cuts(owner))
            {
                wires.Add(new TrackCut(ElementId.New(), cut, WireOrigin.Auto));
                cost += CutCost;
            }
            return new(wires, failed, cost);
        }

        // Between two nets on a strip, in the middle of the holes neither needs.
        private IEnumerable<GridPoint> Cuts(int[] owner)
        {
            for (var y = 0; y < _rows; ++y)
            {
                int? last = null;
                for (var x = 0; x < _cols; ++x)
                {
                    var here = owner[(y * _cols) + x];
                    if (here == Free) continue;
                    if (here == Cut)
                    {
                        last = null;
                        continue;
                    }
                    if (last is { } before && owner[(y * _cols) + before] != here && x - before > 1) yield return new((before + x) / 2, y);
                    last = x;
                }
            }
        }

        private readonly record struct Step(int Hole, bool ByLink);

        // Dijkstra from everything joined to the first lead to anything else of the net.
        private (List<Step> Path, double Cost)? Search(int net, int source, int[] owner, int[] parent, bool[] taken, bool[] across, bool[] along)
        {
            var n = _cols * _rows;
            var (best, from, byLink) = (new double[n], new int[n], new bool[n]);
            Array.Fill(best, double.PositiveInfinity);
            var open = new PriorityQueue<int, double>();
            for (var i = 0; i < n; ++i)
            {
                if (owner[i] != net || Find(parent, i) != source) continue;
                (best[i], from[i]) = (0, -1);
                open.Enqueue(i, 0);
            }
            bool MayUse(int hole)
            {
                if (owner[hole] == net) return true;
                if (owner[hole] != Free) return false;
                // Room for a cut on both sides.
                var x = hole % _cols;
                return (x == 0 || owner[hole - 1] is Free or Cut || owner[hole - 1] == net) && (x == _cols - 1 || owner[hole + 1] is Free or Cut || owner[hole + 1] == net);
            }
            void Reach(int hole, int by, double cost, bool link)
            {
                if (cost >= best[hole]) return;
                (best[hole], from[hole], byLink[hole]) = (cost, by, link);
                open.Enqueue(hole, cost);
            }
            while (open.TryDequeue(out var hole, out var cost))
            {
                if (cost > best[hole]) continue;
                if (owner[hole] == net && Find(parent, hole) != source)
                {
                    var path = new List<Step>();
                    for (var h = hole; h >= 0; h = from[h]) path.Add(new(h, byLink[h]));
                    path.Reverse();
                    return (path, cost);
                }
                var (x, y) = (hole % _cols, hole / _cols);
                if (x > 0 && MayUse(hole - 1)) Reach(hole - 1, hole, cost + StripCost, false);
                if (x < _cols - 1 && MayUse(hole + 1)) Reach(hole + 1, hole, cost + StripCost, false);
                if (!_links || taken[hole]) continue;
                foreach (var (dx, dy) in ((int, int)[])[(0, 1), (0, -1), (1, 0), (-1, 0)])
                {
                    var lying = dy == 0 ? along : across;
                    if (lying[hole]) continue;
                    var over = 0.0;
                    for (var length = 1; length <= LongestLink; ++length)
                    {
                        var (qx, qy) = (x + (dx * length), y + (dy * length));
                        if (qx < 0 || qy < 0 || qx >= _cols || qy >= _rows) break;
                        var q = (qy * _cols) + qx;
                        if (lying[q]) break;
                        if (_body[q]) over += OverBodyCost;
                        if (taken[q] || !MayUse(q)) continue;
                        Reach(q, hole, cost + LinkCost + (length * LinkLengthCost) + over, true);
                    }
                }
            }
            return null;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        private static void Union(int[] parent, int a, int b) => parent[Find(parent, b)] = Find(parent, a);
    }
}
