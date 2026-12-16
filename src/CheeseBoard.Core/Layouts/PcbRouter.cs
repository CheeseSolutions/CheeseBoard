using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// The autorouter for PCBs (through <see cref="Autorouter"/>): A* on a grid of a quarter pitch, along, across and
/// diagonally, with vias between two layers, or wire links on a board with one. Every step keeps the rules' clearance to
/// all copper of other nets, measured exactly. Nets are routed one after another, in several orders; those with a fill of
/// their own go last, for the leads the fill does not reach.
/// </summary>
internal static class PcbRouter
{
    private const int Free = -1;
    private const int Blocked = -2;
    private const int PerPitch = 4;

    private const double TopCost = 1.15;
    private const double TurnCost = 0.2;
    private const double ViaCost = 10;
    private const double LinkCost = 40;
    private const int LongestLink = 12;

    private static readonly (int X, int Y)[] Steps = [(1, 0), (0, 1), (1, 1), (-1, 1), (-1, 0), (0, -1), (-1, -1), (1, -1)];

    public static AutorouteResult Route(Project project, Layout layout, Netlist netlist, AutorouteOptions options, IProgress<AutorouteProgress>? progress, CancellationToken cancel)
    {
        var start = options.RipUpAutoWires ? RipUp(project, layout, netlist, options.Nets) : layout;
        var context = new Context(project, start, netlist, options.AllowJumpers);
        return RouteOrders.Best([.. context.Nets.Where(n => options.Nets?.Contains(n) != false)], [.. start.Wires.Where(w => w.Origin == WireOrigin.Auto)], options,
            order => context.Run(order, cancel), progress, cancel);
    }

    private static Layout RipUp(Project project, Layout layout, Netlist netlist, IReadOnlySet<string>? nets)
    {
        if (nets is null) return Autorouter.RipUp(project, layout, netlist, null);
        var copper = BoardAnalysis.Analyze(project, layout, netlist).Copper!;
        var mine = Enumerable.Range(0, copper.Items.Count).Where(i => copper.Items[i].Wire is not null && copper.NetsOf(copper.Group(i)).Any(nets.Contains)).Select(i => copper.Items[i].Wire!.Value).ToHashSet();
        return layout with { Wires = [.. layout.Wires.Where(w => w.Origin != WireOrigin.Auto || !mine.Contains(w.Id))] };
    }

    // The copper of one attempt: who may step where.
    private sealed class Board(int[] steps, int[] pads)
    {
        /// <summary>Per layer, position and one of the first four directions: whose track may go there.</summary>
        public int[] Steps { get; } = steps;

        /// <summary>Per position: whose via (or link's end) may be there.</summary>
        public int[] Pads { get; } = pads;

        public Board Clone() => new((int[])Steps.Clone(), (int[])Pads.Clone());
    }

    private sealed class Context
    {
        private readonly Layout _layout;
        private readonly Project _project;
        private readonly Netlist _netlist;
        private readonly PcbRules _rules;
        private readonly bool _links;
        private readonly int _columns, _rows, _layers;
        private readonly double _track, _clearance, _pad, _drill;
        private readonly Board _board;
        private readonly PcbCopper _copper;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
        private readonly HashSet<GridPoint> _covered = [];
        private readonly HashSet<GridPoint> _screws = [];
        private readonly HashSet<string> _hopeless = new(StringComparer.Ordinal);

        public Context(Project project, Layout layout, Netlist netlist, bool links)
        {
            (_project, _layout, _netlist, _rules) = (project, layout, netlist, layout.PcbRules);
            _layers = _rules.CopperLayers.Length;
            _links = links && _layers == 1;
            // One step past the outer holes on every side: that is still inside the board.
            (_columns, _rows) = ((PerPitch * (layout.Board.Columns - 1)) + 3, (PerPitch * (layout.Board.Rows - 1)) + 3);
            (_track, _clearance) = (Units.ToMm(_rules.TrackWidth) / 2, Units.ToMm(_rules.Clearance));
            (_pad, _drill) = _layers == 1 ? (0.4 + Units.ToMm(_rules.PadRing), 0.8) : (Units.ToMm(_rules.ViaDiameter) / 2, Units.ToMm(_rules.ViaDrill));
            foreach (var net in netlist.Nets) _index.TryAdd(net.Name, _index.Count);
            var analysis = BoardAnalysis.Analyze(project, layout, netlist);
            _copper = analysis.Copper!;
            _board = new(new int[_layers * _columns * _rows * 4], new int[_columns * _rows]);
            Array.Fill(_board.Steps, Free);
            Array.Fill(_board.Pads, Free);
            for (var i = 0; i < _copper.Items.Count; ++i)
            {
                var nets = _copper.NetsOf(_copper.Group(i));
                Stamp(_board, _copper.Items[i], nets.Count == 1 ? _index[nets.First()] : Blocked);
                if (nets.Count > 1) _hopeless.UnionWith(nets);
            }
            foreach (var screw in _copper.Screws) Stamp(_board, screw with { Radius = screw.Radius - _clearance }, Blocked);
            _screws = [.. PlaceableParts.Screws(layout).SelectMany(s => s.Holes)];
            foreach (var part in PlaceableParts.Collect(project, layout, netlist).Where(p => p.Placement is not null)) _covered.UnionWith(part.Covered(part.Placement!.Value));
            var poured = _rules.CopperLayers.Select(_rules.Pour).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var length = analysis.Ratsnest.GroupBy(r => r.Net).ToDictionary(g => g.Key, g => g.Sum(r => GridPoint.Distance(r.A, r.B)));
            Nets = [.. analysis.Nets.Where(n => !n.IsRouted || poured.Contains(n.Name)).Select(n => n.Name).OrderBy(poured.Contains).ThenBy(n => length.GetValueOrDefault(n)).ThenBy(n => n, StringComparer.Ordinal)];
            Poured = poured;
        }

        /// <summary>The nets to route, the shortest first and the filled ones last.</summary>
        public List<string> Nets { get; }

        private HashSet<string> Poured { get; }

        private static double Mm(int step) => (step - 1) * Units.ToMm(Units.StandardPitch) / PerPitch;

        private Vec2 At(int cell) => new(Mm(cell % _columns), Mm(cell / _columns));

        private Point Nm(int cell) => new((((long)(cell % _columns)) - 1) * Units.StandardPitch / PerPitch, (((long)(cell / _columns)) - 1) * Units.StandardPitch / PerPitch);

        private static void Claim(ref int owner, int net) => owner = owner == Free || owner == net ? net : Blocked;

        // Everything within reach of a piece of copper is for its net alone.
        private void Stamp(Board board, CopperItem item, int net)
        {
            var step = Mm(2);
            var (forTrack, forPad) = (_clearance + _track - 1e-6, _clearance + _pad - 1e-6);
            // Not in its own net's pads either: drills keep apart.
            var forDrill = item.Drill > 0 ? (_drill / 2) + 0.25 + (item.Drill / 2) : 0;
            var reach = item.Radius + Math.Max(forTrack, forPad) + step;
            var (x0, x1) = (Math.Max(0, (int)(((Math.Min(item.A.X, item.B.X) - reach) / step) + 1)), Math.Min(_columns - 1, (int)(((Math.Max(item.A.X, item.B.X) + reach) / step) + 2)));
            var (y0, y1) = (Math.Max(0, (int)(((Math.Min(item.A.Y, item.B.Y) - reach) / step) + 1)), Math.Min(_rows - 1, (int)(((Math.Max(item.A.Y, item.B.Y) + reach) / step) + 2)));
            for (var y = y0; y <= y1; ++y)
            {
                for (var x = x0; x <= x1; ++x)
                {
                    var cell = (y * _columns) + x;
                    var at = At(cell);
                    if (item.DistanceTo(at) < forPad) Claim(ref board.Pads[cell], net);
                    if (forDrill > 0 && (item.A - at).Length < forDrill) board.Pads[cell] = Blocked;
                    for (var d = 0; d < 4; ++d)
                    {
                        if (item.DistanceTo(at, at + (new Vec2(Steps[d].X, Steps[d].Y) * step)) >= forTrack) continue;
                        for (var layer = 0; layer < _layers; ++layer)
                        {
                            if (item.IsOn((CopperLayer)layer)) Claim(ref board.Steps[(((layer * _rows * _columns) + cell) * 4) + d], net);
                        }
                    }
                }
            }
        }

        // The positions from which a track can leave a piece of copper: on its middle.
        private IEnumerable<int> Nodes(CopperItem item)
        {
            var step = Mm(2);
            var near = item.Radius / 2;
            for (var y = Math.Max(0, (int)(((Math.Min(item.A.Y, item.B.Y) - near) / step) + 1)); y <= Math.Min(_rows - 1, (int)(((Math.Max(item.A.Y, item.B.Y) + near) / step) + 1.001)); ++y)
            {
                for (var x = Math.Max(0, (int)(((Math.Min(item.A.X, item.B.X) - near) / step) + 1)); x <= Math.Min(_columns - 1, (int)(((Math.Max(item.A.X, item.B.X) + near) / step) + 1.001)); ++x)
                {
                    var cell = (y * _columns) + x;
                    if (CopperItem.ToSegment(At(cell), item.A, item.B) > near) continue;
                    for (var layer = 0; layer < _layers; ++layer)
                    {
                        if (item.IsOn((CopperLayer)layer)) yield return (layer * _rows * _columns) + cell;
                    }
                }
            }
        }

        public RouteAttempt Run(IReadOnlyList<string> order, CancellationToken cancel)
        {
            var board = _board.Clone();
            var (wires, failed, cost) = (new List<BoardWire>(), new List<string>(), 0.0);
            // A fill is whole again only when the others have their tracks.
            foreach (var name in order.OrderBy(Poured.Contains))
            {
                var net = _index[name];
                var copper = Poured.Contains(name) ? BoardAnalysis.Analyze(_project, _layout with { Wires = [.. _layout.Wires, .. wires] }, _netlist).Copper! : _copper;
                // The pieces of the net: all positions of each.
                var pieces = copper.Groups.Where(g => copper.NetsOf(copper.Group(g[0])).Contains(name)).Select(g => g.SelectMany(i => Nodes(copper.Items[i])).ToHashSet()).ToList();
                var ok = !_hopeless.Contains(name);
                while (ok && pieces.Count > 1)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (Search(board, net, pieces) is not var (path, reached, price))
                    {
                        ok = false;
                        break;
                    }
                    cost += price;
                    foreach (var (wire, items) in Wires(path))
                    {
                        wires.Add(wire);
                        foreach (var item in items)
                        {
                            Stamp(board, item, net);
                            pieces[0].UnionWith(Nodes(item));
                        }
                    }
                    pieces[0].UnionWith(pieces[reached]);
                    pieces.RemoveAt(reached);
                }
                if (!ok) failed.Add(name);
            }
            return new(wires, failed, cost);
        }

        // Tracks, vias and links along a path of positions.
        private IEnumerable<(BoardWire Wire, List<CopperItem> Items)> Wires(List<int> path)
        {
            var size = _rows * _columns;
            var run = new List<int> { path[0] };
            for (var i = 1; i <= path.Count; ++i)
            {
                var (from, to) = (path[i - 1], i < path.Count ? path[i] : -1);
                var steps = to >= 0 && from / size == to / size && Math.Abs((from % size % _columns) - (to % size % _columns)) <= 1 && Math.Abs((from % size / _columns) - (to % size / _columns)) <= 1;
                if (steps)
                {
                    run.Add(to);
                    continue;
                }
                if (run.Count > 1)
                {
                    var points = Trace.Simplify([.. run.Select(n => new GridPoint(n % size % _columns, n % size / _columns))]);
                    var corners = points.Select(p => (p.Y * _columns) + p.X).ToList();
                    var layer = (CopperLayer)(run[0] / size);
                    var track = new PcbTrack(ElementId.New(), layer, [.. corners.Select(Nm)], _rules.TrackWidth, WireOrigin.Auto);
                    yield return (track, [.. corners.Skip(1).Select((c, k) => new CopperItem(layer, At(corners[k]), At(c), _track, false, 0, track.Id, null))]);
                }
                if (to < 0) yield break;
                var (a, b) = (At(from % size), At(to % size));
                if (from % size == to % size)
                {
                    var via = new Via(ElementId.New(), Nm(from % size), WireOrigin.Auto);
                    yield return (via, [new CopperItem(null, a, a, _pad, false, _drill, via.Id, null)]);
                }
                else
                {
                    var link = new Jumper(ElementId.New(), HoleAt(from), HoleAt(to), WireOrigin.Auto);
                    yield return (link, [new CopperItem(null, a, a, _pad, false, _drill, link.Id, null), new CopperItem(null, b, b, _pad, false, _drill, link.Id, null)]);
                }
                run = [to];
            }
        }

        private GridPoint HoleAt(int cell) => new(((cell % _columns) - 1) / PerPitch, ((cell / _columns) - 1) / PerPitch);

        private static bool IsHole(int x, int y) => (x - 1) % PerPitch == 0 && (y - 1) % PerPitch == 0 && x >= 1 && y >= 1;

        // A* from the first piece to the nearest other one.
        private (List<int> Path, int Piece, double Cost)? Search(Board board, int net, List<HashSet<int>> pieces)
        {
            var size = _rows * _columns;
            var (best, from) = (new double[size * _layers], new int[size * _layers]);
            Array.Fill(best, double.PositiveInfinity);
            var target = new Dictionary<int, int>();
            var (tx0, ty0, tx1, ty1) = (int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);
            for (var i = 1; i < pieces.Count; ++i)
            {
                foreach (var node in pieces[i])
                {
                    target.TryAdd(node, i);
                    var (x, y) = (node % size % _columns, node % size / _columns);
                    (tx0, ty0, tx1, ty1) = (Math.Min(tx0, x), Math.Min(ty0, y), Math.Max(tx1, x), Math.Max(ty1, y));
                }
            }
            // How far at least to the box round the targets.
            double Ahead(int cell)
            {
                var (x, y) = (cell % _columns, cell / _columns);
                var (dx, dy) = (Math.Max(0, Math.Max(tx0 - x, x - tx1)), Math.Max(0, Math.Max(ty0 - y, y - ty1)));
                return Math.Max(dx, dy) + (0.414 * Math.Min(dx, dy));
            }
            var open = new PriorityQueue<(int Node, double Cost), double>();
            void Reach(int node, int by, double cost)
            {
                if (cost >= best[node] - 1e-9) return;
                (best[node], from[node]) = (cost, by);
                open.Enqueue((node, cost), cost + Ahead(node % size));
            }
            foreach (var node in pieces[0]) Reach(node, -1, 0);
            while (open.TryDequeue(out var next, out _))
            {
                var (node, cost) = next;
                if (cost > best[node] + 1e-9) continue;
                if (target.TryGetValue(node, out var piece))
                {
                    var path = new List<int>();
                    for (var n = node; n >= 0; n = from[n]) path.Add(n);
                    path.Reverse();
                    return (path, piece, cost);
                }
                var (layer, cell) = (node / size, node % size);
                var (x, y) = (cell % _columns, cell / _columns);
                var came = from[node] >= 0 && from[node] / size == layer ? cell - (from[node] % size) : 0;
                var factor = layer == (int)CopperLayer.Top ? TopCost : 1;
                for (var d = 0; d < 8; ++d)
                {
                    var (nx, ny) = (x + Steps[d].X, y + Steps[d].Y);
                    if (nx < 0 || ny < 0 || nx >= _columns || ny >= _rows) continue;
                    // The last four directions are the first four from the other end.
                    var edge = d < 4 ? node : (layer * size) + (ny * _columns) + nx;
                    if (board.Steps[(edge * 4) + (d % 4)] is var owner && owner != Free && owner != net) continue;
                    var delta = (ny * _columns) + nx - cell;
                    Reach(node + delta, node, cost + ((d % 4 < 2 ? 1 : 1.414) * factor) + (came != 0 && came != delta ? TurnCost : 0));
                }
                if (_layers > 1)
                {
                    if (board.Pads[cell] is var owner && (owner == Free || owner == net)) Reach((node + size) % (2 * size), node, cost + ViaCost);
                }
                else if (_links && IsHole(x, y) && Open(x, y))
                {
                    foreach (var (dx, dy) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                    {
                        var over = 0;
                        for (var length = 1; length <= LongestLink; ++length)
                        {
                            var (nx, ny) = (x + (dx * length * PerPitch), y + (dy * length * PerPitch));
                            if (nx < 1 || ny < 1 || nx >= _columns - 1 || ny >= _rows - 1) break;
                            if (_screws.Contains(HoleAt((ny * _columns) + nx))) break;
                            if (_covered.Contains(HoleAt((ny * _columns) + nx))) ++over;
                            if (length > 1 && Open(nx, ny)) Reach((ny * _columns) + nx, node, cost + LinkCost + length + (over * 12));
                        }
                    }
                }
            }
            return null;

            bool Open(int x, int y) => board.Pads[(y * _columns) + x] is var owner && (owner == Free || owner == net) && !_covered.Contains(HoleAt((y * _columns) + x));
        }
    }
}
