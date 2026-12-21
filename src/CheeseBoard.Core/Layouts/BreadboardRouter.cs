using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// The autorouter for breadboards (through <see cref="Autorouter"/>): joins the half columns a net's leads are in by jumper
/// wires between free holes. Ground and the supply go by the rails. A net whose columns run out of holes goes on in an
/// empty one.
/// </summary>
internal static class BreadboardRouter
{
    private const int Free = -1;
    private const int Foreign = -2;

    private const double WireCost = 10;
    private const double LengthCost = 0.5;
    // Long wires cost more than in proportion: two short ones are tidier than one across the board.
    private const double LengthSquaredCost = 0.03;
    // Breadboard wires go along a row or a column where they can.
    private const double DiagonalCost = 5;
    // Across the gap: only where a net has columns in both halves, never to the rail of the other half.
    private const double GapCost = 6;
    // Per hole a wire passes over: another wire, or a part's body (BodyWeight times as much).
    private const double OverCost = 0.5;
    private const double LastHoleCost = 3;
    private const double EmptyColumnCost = 6;

    // Ground and the supply from column to column, past their rails: only where there is no other way.
    private const double PastRailCost = 25;

    // A bridge between the rails, per column from the nearer end of the board.
    private const double BridgeInsideCost = 0.3;

    public static AutorouteResult Route(Project project, Layout layout, Netlist netlist, AutorouteOptions options, IProgress<AutorouteProgress>? progress, CancellationToken cancel)
    {
        var start = options.RipUpAutoWires ? Autorouter.RipUp(project, layout, netlist, options.Nets) : layout;
        var context = new Context(project, start, netlist, options.AllowJumpers);
        return RouteOrders.Best([.. context.Nets.Where(n => options.Nets?.Contains(n) != false)], [.. start.Wires.Where(w => w.Origin == WireOrigin.Auto)], options,
            order => context.Run(order, cancel), progress, cancel);
    }

    private sealed class Context
    {
        private readonly Layout _layout;
        private readonly bool _wires;
        private readonly IReadOnlyList<IReadOnlyList<GridPoint>> _pieces;
        private readonly Dictionary<GridPoint, int> _pieceOf = [];
        private readonly UnionFind<int> _joined = new();
        private readonly int[] _owner;
        private readonly int[] _railFor;
        private readonly HashSet<GridPoint> _taken = [];
        // How much lies over a hole: bodies and wires in wires (a body counts as BodyWeight), to go round them.
        private readonly int[,] _over;
        private const int BodyWeight = 6;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
        private readonly Dictionary<int, List<int>> _leads = [];
        private readonly HashSet<int> _hopeless = [];
        private readonly List<(int Net, int Top, int Bottom)> _bridges = [];

        public Context(Project project, Layout layout, Netlist netlist, bool wires)
        {
            (_layout, _wires) = (layout, wires);
            _pieces = BoardConductors.Of(layout).Pieces;
            for (var i = 0; i < _pieces.Count; ++i)
            {
                _joined.Add(i);
                foreach (var hole in _pieces[i]) _pieceOf[hole] = i;
            }
            _over = new int[layout.Board.Columns, layout.Board.Rows];
            foreach (var net in netlist.Nets) _index.TryAdd(net.Name, _index.Count);
            var nets = new HashSet<int>?[_pieces.Count];
            foreach (var part in PlaceableParts.Collect(project, layout, netlist).Where(p => p.Placement is not null))
            {
                var at = part.Placement!.Value;
                var byName = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < part.Footprint.Pads.Length; ++i)
                {
                    var hole = at.Apply(part.Footprint.Pads[i].Offset);
                    int? net = part.PadNets[i] is { } name && _index.TryGetValue(name, out var found) ? found : null;
                    if (!_pieceOf.TryGetValue(hole, out var piece))
                    {
                        // A lead beside the holes connects to nothing.
                        if (net is { } lost) _hopeless.Add(lost);
                        continue;
                    }
                    _taken.Add(hole);
                    if (!byName.TryAdd(part.Footprint.Pads[i].Name, piece)) _joined.Union(byName[part.Footprint.Pads[i].Name], piece);
                    // A lead on no net keeps its column to itself.
                    (nets[piece] ??= []).Add(net ?? Foreign);
                    if (net is not { } n) continue;
                    if (!_leads.TryGetValue(n, out var leads)) _leads[n] = leads = [];
                    leads.Add(piece);
                }
                foreach (var hole in part.Covered(at))
                {
                    if (!layout.Board.Contains(hole)) continue;
                    _taken.Add(hole);
                    _over[hole.X, hole.Y] += BodyWeight;
                }
            }
            foreach (var jumper in layout.Wires.OfType<Jumper>())
            {
                _taken.UnionWith(jumper.Holes);
                if (_pieceOf.TryGetValue(jumper.A, out var a) && _pieceOf.TryGetValue(jumper.B, out var b)) _joined.Union(a, b);
                foreach (var hole in Under(jumper.A, jumper.B)) ++_over[hole.X, hole.Y];
            }
            _owner = new int[_pieces.Count];
            foreach (var group in _joined.Groups())
            {
                var owners = group.SelectMany(i => nets[i] ?? []).Distinct().ToList();
                foreach (var i in group) _owner[i] = owners.Count switch { 0 => Free, 1 => owners[0], _ => Foreign };
                if (owners.Count > 1) _hopeless.UnionWith(owners.Where(o => o >= 0));
            }
            var (plus, minus) = Breadboard.RailNets(netlist.Nets.Select(n => (n.Name, n.Pins.Length)));
            _railFor = [.. _pieces.Select(p => !Breadboard.IsRail(p[0].Y) ? Free : (Breadboard.IsPlus(p[0].Y) ? plus : minus) is { } net ? _index[net] : Foreign)];
            foreach (var net in _railFor.Where(n => n >= 0).Distinct())
            {
                if (!_leads.TryGetValue(net, out var leads)) continue;
                var halves = leads.Select(p => _pieces[p][0].Y >= Breadboard.LowerRow).Distinct().Count();
                var rails = Enumerable.Range(0, _pieces.Count).Where(i => _railFor[i] == net).OrderBy(i => _pieces[i][0].Y).ToList();
                if (halves == 2 && rails.Count == 2 && rails.All(r => _owner[r] == Free || _owner[r] == net) && _joined.Find(rails[0]) != _joined.Find(rails[1])) _bridges.Add((net, rails[0], rails[1]));
            }
            Nets = [.. netlist.Nets.Select(n => n.Name).Where(n => _leads.ContainsKey(_index[n])).OrderBy(n => _leads[_index[n]].Distinct().Count()).ThenBy(n => n, StringComparer.Ordinal)];
        }

        /// <summary>The nets with leads on the board, the smallest first.</summary>
        public List<string> Nets { get; }

        // The holes a straight wire passes over, without its ends.
        private IEnumerable<GridPoint> Under(GridPoint a, GridPoint b)
        {
            var steps = Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            for (var i = 1; i < steps; ++i)
            {
                var at = new GridPoint((int)Math.Round(a.X + ((b.X - a.X) * (double)i / steps)), (int)Math.Round(a.Y + ((b.Y - a.Y) * (double)i / steps)));
                if (_layout.Board.Contains(at)) yield return at;
            }
        }

        public RouteAttempt Run(IReadOnlyList<string> order, CancellationToken cancel)
        {
            var (owner, over) = ((int[])_owner.Clone(), (int[,])_over.Clone());
            var taken = new HashSet<GridPoint>(_taken);
            var joined = new UnionFind<int>();
            for (var i = 0; i < _pieces.Count; ++i) joined.Union(_joined.Find(i), i);
            var (wires, failed, cost) = (new List<BoardWire>(), new List<string>(), 0.0);
            void Add(GridPoint a, GridPoint b, int net)
            {
                wires.Add(new Jumper(ElementId.New(), a, b, WireOrigin.Auto));
                taken.Add(a);
                taken.Add(b);
                owner[_pieceOf[a]] = owner[_pieceOf[b]] = net;
                joined.Union(_pieceOf[a], _pieceOf[b]);
                foreach (var hole in Under(a, b)) ++over[hole.X, hole.Y];
            }
            // Ground and the supply with leads in both halves: their top and bottom rails joined first, by one wire across the
            // board where it is in nobody's way, so each lead takes a short wire to the rail beside its half.
            if (_wires)
            {
                foreach (var (net, top, bottom) in _bridges)
                {
                    if (Bridge(top, bottom, taken, over) is not var (a, b, price)) continue;
                    Add(a, b, net);
                    cost += price;
                }
            }
            foreach (var name in order)
            {
                var net = _index[name];
                var leads = _leads[net];
                var ok = !_hopeless.Contains(net);
                while (leads.Select(joined.Find).Distinct().Count() is > 1 and var apart)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!_wires || Search(net, joined.Find(leads[0]), apart > 2, owner, taken, over, joined) is not var (path, price))
                    {
                        ok = false;
                        break;
                    }
                    cost += price;
                    foreach (var (a, b) in path) Add(a, b, net);
                }
                if (!ok) failed.Add(name);
            }
            cost -= Straighten(wires, taken, over);
            return new(wires, failed, cost);
        }

        // Each wire taken up and laid again between the same two pieces, through the holes that suit it best now that every
        // other wire is in: the router chose holes one connection at a time, before it knew where the rest would go.
        // Returns how much cheaper the wiring became.
        private double Straighten(List<BoardWire> wires, HashSet<GridPoint> taken, int[,] over)
        {
            var saved = 0.0;
            for (var pass = 0; pass < 2; ++pass)
            {
                var changed = false;
                for (var w = 0; w < wires.Count; ++w)
                {
                    if (wires[w] is not Jumper { A: var a, B: var b } jumper) continue;
                    var (pa, pb) = (_pieceOf[a], _pieceOf[b]);
                    // Rail to rail is a bridge, placed by its own rule.
                    if (_railFor[pa] != Free && _railFor[pb] != Free) continue;
                    foreach (var hole in Under(a, b)) --over[hole.X, hole.Y];
                    taken.Remove(a);
                    taken.Remove(b);
                    double Price(GridPoint x, GridPoint y)
                    {
                        var price = WirePrice(x, y);
                        foreach (var hole in Under(x, y)) price += over[hole.X, hole.Y] * OverCost;
                        return price;
                    }
                    var (bestA, bestB, best) = (a, b, Price(a, b));
                    var was = best;
                    foreach (var x in _pieces[pa])
                    {
                        if (taken.Contains(x)) continue;
                        foreach (var y in _pieces[pb])
                        {
                            if (taken.Contains(y) || WirePrice(x, y) >= best) continue;
                            var price = Price(x, y);
                            if (price < best - 1e-9) (bestA, bestB, best) = (x, y, price);
                        }
                    }
                    taken.Add(bestA);
                    taken.Add(bestB);
                    foreach (var hole in Under(bestA, bestB)) ++over[hole.X, hole.Y];
                    if (bestA == a && bestB == b) continue;
                    wires[w] = jumper with { A = bestA, B = bestB };
                    saved += was - best;
                    changed = true;
                }
                if (!changed) break;
            }
            return saved;
        }

        // The cheapest straight wire from one rail to the other: few things under it, near an end of the board.
        private (GridPoint A, GridPoint B, double Price)? Bridge(int top, int bottom, HashSet<GridPoint> taken, int[,] over)
        {
            (GridPoint, GridPoint, double)? best = null;
            var columns = _layout.Board.Columns;
            foreach (var a in _pieces[top])
            {
                var b = new GridPoint(a.X, _pieces[bottom][0].Y);
                if (taken.Contains(a) || taken.Contains(b) || !_pieceOf.TryGetValue(b, out var piece) || piece != bottom) continue;
                var price = WireCost + (Math.Min(a.X, columns - 1 - a.X) * BridgeInsideCost);
                foreach (var hole in Under(a, b)) price += over[hole.X, hole.Y] * OverCost;
                if (best is not { } known || price < known.Item3) best = (a, b, price);
            }
            return best;
        }

        private static double WirePrice(GridPoint a, GridPoint b)
        {
            var length = GridPoint.Distance(a, b);
            return (length * LengthCost) + (length * length * LengthSquaredCost) + (a.X != b.X && a.Y != b.Y ? DiagonalCost + Math.Abs(a.Y - b.Y) : 0)
                + (a.Y < Breadboard.LowerRow != b.Y < Breadboard.LowerRow ? GapCost : 0);
        }

        // Dijkstra over the columns and rails, from all that is joined to the first lead to anything else of the net.
        private (List<(GridPoint A, GridPoint B)> Path, double Cost)? Search(int net, int source, bool more, int[] owner, HashSet<GridPoint> taken, int[,] over, UnionFind<int> joined)
        {
            var count = _pieces.Count;
            var free = new List<GridPoint>[count];
            var left = new Dictionary<int, int>();
            for (var i = 0; i < count; ++i)
            {
                var usable = owner[i] == net || (owner[i] == Free && (_railFor[i] == Free || _railFor[i] == net));
                free[i] = usable ? [.. _pieces[i].Where(h => !taken.Contains(h))] : [];
                if (owner[i] == net) left[joined.Find(i)] = left.GetValueOrDefault(joined.Find(i)) + free[i].Count;
            }
            var (best, from, by) = (new double[count], new int[count], new (GridPoint A, GridPoint B)[count]);
            Array.Fill(best, double.PositiveInfinity);
            var open = new PriorityQueue<int, double>();
            for (var i = 0; i < count; ++i)
            {
                if (owner[i] != net || joined.Find(i) != source) continue;
                (best[i], from[i]) = (0, -1);
                open.Enqueue(i, 0);
            }
            // The cheapest way to the rest of the net so far: nothing dearer needs looking at.
            var limit = double.PositiveInfinity;
            var railed = Array.IndexOf(_railFor, net) >= 0;
            while (open.TryDequeue(out var piece, out var cost))
            {
                if (cost > best[piece]) continue;
                var mine = owner[piece] == net;
                var start = mine && joined.Find(piece) == source;
                if (mine && !start)
                {
                    var path = new List<(GridPoint, GridPoint)>();
                    for (var i = piece; from[i] >= 0; i = from[i]) path.Add(by[i]);
                    path.Reverse();
                    return (path, cost);
                }
                var leaving = cost + WireCost + (start && free[piece].Count == 1 ? LastHoleCost : 0);
                for (var to = 0; to < count; ++to)
                {
                    if (to == piece || free[to].Count == 0 || best[to] <= leaving) continue;
                    var target = owner[to] == net;
                    // Two last holes joined: the rest of the net could not go on from there.
                    if (more && start && target && left[source] + left[joined.Find(to)] <= 2) continue;
                    var arriving = leaving + (target ? (free[to].Count == 1 ? LastHoleCost : 0) : _railFor[to] == net ? 0 : EmptyColumnCost)
                        + (railed && _railFor[to] != net && _railFor[piece] != net ? PastRailCost : 0);
                    if (arriving >= Math.Min(limit, best[to])) continue;
                    foreach (var a in free[piece])
                    {
                        if (!start && a == by[piece].B) continue;
                        foreach (var b in free[to])
                        {
                            var price = arriving + WirePrice(a, b);
                            if (price >= Math.Min(limit, best[to])) continue;
                            foreach (var hole in Under(a, b)) price += over[hole.X, hole.Y] * OverCost;
                            if (price >= best[to]) continue;
                            (best[to], from[to], by[to]) = (price, piece, (a, b));
                            if (target) limit = Math.Min(limit, price);
                        }
                    }
                    if (from[to] == piece && !double.IsPositiveInfinity(best[to])) open.Enqueue(to, best[to]);
                }
            }
            return null;
        }
    }
}
