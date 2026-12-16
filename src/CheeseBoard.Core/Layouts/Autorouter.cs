using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>Options of the <see cref="Autorouter"/>.</summary>
public sealed record AutorouteOptions
{
    /// <summary>Allow insulated jumpers on the component side.</summary>
    public bool AllowJumpers { get; init; } = true;

    /// <summary>The longest jumper, in holes.</summary>
    public int MaxJumperLength { get; init; } = 12;

    /// <summary>The fixed cost of a jumper, in holes of trace. Higher means fewer jumpers and longer traces.</summary>
    public double JumperCost { get; init; } = 30;

    /// <summary>The cost per hole of jumper length.</summary>
    public double JumperLengthCost { get; init; } = 0.5;

    /// <summary>The cost per hole of a part's body a jumper runs over: it would lie on the part, or have to go round it.</summary>
    public double JumperOverPartCost { get; init; } = 12;

    /// <summary>The cost of a bend in a trace. Higher means straighter, tidier traces.</summary>
    public double TurnCost { get; init; } = 0.6;

    /// <summary>The number of net orderings to try.</summary>
    public int Attempts { get; init; } = 24;

    /// <summary>The random seed, for reproducible results.</summary>
    public int Seed { get; init; } = 12345;

    /// <summary>
    /// Remove the autorouter's earlier wires (of <see cref="Nets"/>, or all) before routing. Manual wires are always kept.
    /// </summary>
    public bool RipUpAutoWires { get; init; }

    /// <summary>Only route these nets; null for all.</summary>
    public IReadOnlySet<string>? Nets { get; init; }
}

/// <summary>A progress report of a running <see cref="Autorouter"/>, after each try.</summary>
/// <param name="Attempt">Net orderings tried so far.</param>
/// <param name="Wires">Every autorouted wire of the best try so far, as in <see cref="AutorouteResult.Wires"/>.</param>
/// <param name="FailedNets">How many nets that try could not connect.</param>
public sealed record AutorouteProgress(int Attempt, ImmutableArray<BoardWire> Wires, int FailedNets);

/// <summary>The outcome of autorouting.</summary>
/// <param name="Wires">
/// Every autorouted wire the layout should have: the kept earlier ones and the new ones. Apply them with
/// <see cref="LayoutEdits.ReplaceAutoWires"/>.
/// </param>
/// <param name="RoutedNets">The nets that were routed and are now connected.</param>
/// <param name="FailedNets">The nets that could not be connected.</param>
/// <param name="Jumpers">The number of new jumpers.</param>
/// <param name="Attempts">How many net orderings were tried.</param>
public sealed record AutorouteResult(ImmutableArray<BoardWire> Wires, ImmutableArray<string> RoutedNets, ImmutableArray<string> FailedNets, int Jumpers, int Attempts)
{
    /// <summary>True if every net that needed routing was routed.</summary>
    public bool IsComplete => FailedNets.IsEmpty;

    /// <summary>The vias on a PCB.</summary>
    public int Vias => Wires.Count(w => w is Via);

    /// <summary>The track cuts on a stripboard.</summary>
    public int Cuts => Wires.Count(w => w is TrackCut);
}

/// <summary>
/// A grid autorouter for perfboards (the other boards go to their own: <see cref="StripRouter"/>,
/// <see cref="BreadboardRouter"/>, and PCBs to <see cref="PcbRouter"/>). Connections are bare-wire traces on the solder side (hole to hole, orthogonal) and,
/// when allowed, straight insulated jumpers on top. Existing wiring is kept, routed around and joined. Nets are routed one
/// after another; several orderings are tried (failed nets first, then random shuffles) and the best result is kept.
/// </summary>
public static class Autorouter
{
    private const int Free = -1;
    private const int Blocked = -2;

    /// <summary>Routes the unrouted nets of a layout.</summary>
    /// <exception cref="ArgumentException">The project has no such layout.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static AutorouteResult Route(Project project, ElementId layout, AutorouteOptions? options = null, IProgress<AutorouteProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Route(project, PlaceableParts.LayoutOf(project, layout), options, progress, cancellationToken);

    /// <summary>Routes the unrouted nets of a layout (which need not be in the project yet).</summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static AutorouteResult Route(Project project, Layout layout, AutorouteOptions? options = null, IProgress<AutorouteProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Route(project, layout, SchematicNetlist.Compute(project), options, progress, cancellationToken);

    internal static AutorouteResult Route(Project project, Layout layout, Netlist netlist, AutorouteOptions? options, IProgress<AutorouteProgress>? progress,
        CancellationToken cancellationToken)
    {
        options ??= new AutorouteOptions();
        if (layout.Kind == LayoutKind.Pcb) return PcbRouter.Route(project, layout, netlist, options, progress, cancellationToken);
        if (layout.Kind == LayoutKind.Breadboard) return BreadboardRouter.Route(project, layout, netlist, options, progress, cancellationToken);
        if (layout.Kind == LayoutKind.Stripboard) return StripRouter.Route(project, layout, netlist, options, progress, cancellationToken);
        var start = options.RipUpAutoWires ? RipUp(project, layout, netlist, options.Nets) : layout;
        var analysis = BoardAnalysis.Analyze(project, start, netlist);
        var kept = start.Wires.Where(w => w.Origin == WireOrigin.Auto).ToImmutableArray();

        var targets = analysis.Nets
            .Where(n => !n.IsRouted && n.ShortedWith.IsEmpty && (options.Nets is null || options.Nets.Contains(n.Name)))
            .Select(n => n.Name)
            .ToList();
        if (targets.Count == 0) return new(kept, [], [], 0, 0);

        var context = new Context(start, analysis, netlist, options);
        var rng = new Random(options.Seed);

        // The first order: nets with the shortest air wires first.
        var ratsLength = analysis.Ratsnest.GroupBy(r => r.Net).ToDictionary(g => g.Key, g => g.Sum(r => GridPoint.Distance(r.A, r.B)));
        var order = targets.OrderBy(n => ratsLength.GetValueOrDefault(n)).ThenBy(n => n, StringComparer.Ordinal).ToList();

        Attempt? best = null;
        var attempts = 0;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Math.Max(1, options.Attempts); ++i)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (tried.Add(string.Join('\u0001', order)))
            {
                var attempt = context.Run(order, cancellationToken);
                ++attempts;
                if (best is null || attempt.CompareTo(best) < 0) best = attempt;
                progress?.Report(new(attempts, [.. kept, .. WithIds(best)], best.Failed.Count));
                // A complete result after a few tries at improving it is good enough.
                if (best.Failed.Count == 0 && attempts >= Math.Min(6, options.Attempts)) break;
                if (attempt.Failed.Count > 0)
                {
                    // Rip up and retry: the failed nets go first next time.
                    var failed = attempt.Failed.ToHashSet(StringComparer.Ordinal);
                    order = [.. attempt.Failed, .. order.Where(n => !failed.Contains(n))];
                    continue;
                }
            }
            order = [.. order.OrderBy(_ => rng.Next())];
        }

        var result = best!;
        var wires = WithIds(result);
        var failedSet = result.Failed.ToHashSet(StringComparer.Ordinal);
        return new([.. kept, .. wires], [.. targets.Where(t => !failedSet.Contains(t))], [.. result.Failed], wires.Count(w => w is Jumper), attempts);
    }

    private static List<BoardWire> WithIds(Attempt attempt) => [.. attempt.Wires.Select(w => w switch
    {
        Trace t => (BoardWire)(t with { Id = ElementId.New() }),
        Jumper j => j with { Id = ElementId.New() },
        _ => w,
    })];

    /// <summary>The layout without the autorouter's wires (those touching the given nets, or all).</summary>
    public static Layout RipUp(Project project, Layout layout, IReadOnlySet<string>? nets = null) =>
        RipUp(project, layout, SchematicNetlist.Compute(project), nets);

    internal static Layout RipUp(Project project, Layout layout, Netlist netlist, IReadOnlySet<string>? nets)
    {
        if (nets is null) return layout with { Wires = [.. layout.Wires.Where(w => w.Origin != WireOrigin.Auto)] };
        var analysis = BoardAnalysis.Analyze(project, layout, netlist);
        return layout with
        {
            Wires = [.. layout.Wires.Where(w => w.Origin != WireOrigin.Auto || !w.Holes.Any(h => analysis.NetsAt(h).Any(nets.Contains)))],
        };
    }

    private sealed class Attempt(List<BoardWire> wires, List<string> failed, double cost) : IComparable<Attempt>
    {
        public List<BoardWire> Wires { get; } = wires;

        public List<string> Failed { get; } = failed;

        public double Cost { get; } = cost;

        public int CompareTo(Attempt? other)
        {
            if (other is null) return -1;
            var c = Failed.Count.CompareTo(other.Failed.Count);
            return c != 0 ? c : Cost.CompareTo(other.Cost);
        }
    }

    /// <summary>The starting state that every attempt copies.</summary>
    private sealed class Context
    {
        private static readonly (int Dx, int Dy)[] Directions = [(1, 0), (0, 1), (-1, 0), (0, -1)];

        private readonly int _cols;
        private readonly int _rows;
        // Per hole: Free, Blocked (a lead or wire on no single net) or the index of the net there.
        private readonly int[] _baseOwner;
        // Per hole: a lead or a part's body is there, so no jumper may end in it.
        private readonly bool[] _noJumperEnd;
        private readonly bool[] _baseJumperEnd;
        // Per hole: a part's body lies over it.
        private readonly bool[] _body;
        // Per hole: a screw's head lies over it; nothing passes.
        private readonly bool[] _screw;
        // Per hole: a union-find parent; holes already connected share a root.
        private readonly int[] _baseParent;
        private readonly Dictionary<string, int> _netIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<int, List<int>> _netPadHoles = [];
        private readonly AutorouteOptions _options;

        public Context(Layout layout, BoardAnalysis analysis, Netlist netlist, AutorouteOptions options)
        {
            _options = options;
            var board = layout.Board;
            _cols = board.Columns;
            _rows = board.Rows;
            var n = _cols * _rows;
            _baseOwner = new int[n];
            _noJumperEnd = new bool[n];
            _baseJumperEnd = new bool[n];
            _body = new bool[n];
            _screw = new bool[n];
            _baseParent = new int[n];
            foreach (var net in netlist.Nets) _netIndex.TryAdd(net.Name, _netIndex.Count);

            var grouped = new bool[n];
            for (var i = 0; i < n; ++i)
            {
                _baseParent[i] = i;
                var hole = Hole(i);
                if (!analysis.IsUsed(hole))
                {
                    _baseOwner[i] = Free;
                    continue;
                }
                var nets = analysis.NetsAt(hole);
                _baseOwner[i] = nets.Count == 1 && _netIndex.TryGetValue(nets.First(), out var ni) ? ni : Blocked;
                if (grouped[i]) continue;
                foreach (var h in analysis.ConnectedHoles(hole))
                {
                    if (!board.Contains(h)) continue;
                    var j = Index(h);
                    _baseParent[j] = i;
                    grouped[j] = true;
                }
            }
            foreach (var (hole, pads) in analysis.PadsByHole)
            {
                if (!board.Contains(hole)) continue;
                var i = Index(hole);
                _noJumperEnd[i] = true;
                foreach (var pad in pads)
                {
                    if (!analysis.PadNets.TryGetValue((pad.Component, pad.Pad.Name), out var netName) || !_netIndex.TryGetValue(netName, out var ni)) continue;
                    if (!_netPadHoles.TryGetValue(ni, out var list)) _netPadHoles[ni] = list = [];
                    list.Add(i);
                }
            }
            foreach (var hole in PlaceableParts.Screws(layout).SelectMany(s => s.Holes).Where(board.Contains))
            {
                _screw[Index(hole)] = _noJumperEnd[Index(hole)] = true;
                _baseOwner[Index(hole)] = Blocked;
            }
            // A jumper cannot end under a part: the hole is covered.
            foreach (var part in analysis.Placed)
            {
                var body = part.Body;
                for (var y = Math.Max(0, (int)Math.Ceiling(body.Min.Y)); y <= Math.Min(_rows - 1, (int)Math.Floor(body.Max.Y)); ++y)
                {
                    for (var x = Math.Max(0, (int)Math.Ceiling(body.Min.X)); x <= Math.Min(_cols - 1, (int)Math.Floor(body.Max.X)); ++x)
                    {
                        if (x > body.Min.X && x < body.Max.X && y > body.Min.Y && y < body.Max.Y) _body[y * _cols + x] = _noJumperEnd[y * _cols + x] = true;
                    }
                }
            }
            foreach (var wire in layout.Wires)
            {
                if (wire is not Jumper j) continue;
                foreach (var h in j.Holes)
                {
                    if (board.Contains(h)) _baseJumperEnd[Index(h)] = true;
                }
            }
        }

        private int Index(GridPoint p) => p.Y * _cols + p.X;

        private GridPoint Hole(int i) => new(i % _cols, i / _cols);

        public Attempt Run(IReadOnlyList<string> order, CancellationToken ct)
        {
            var owner = (int[])_baseOwner.Clone();
            var jumperEnd = (bool[])_baseJumperEnd.Clone();
            var parent = (int[])_baseParent.Clone();
            var wires = new List<BoardWire>();
            var failed = new List<string>();
            var cost = 0.0;

            foreach (var netName in order)
            {
                ct.ThrowIfCancellationRequested();
                if (!_netIndex.TryGetValue(netName, out var net) || !_netPadHoles.TryGetValue(net, out var pads) || pads.Count < 2) continue;
                var ok = true;
                // Join the net's islands one by one until it is a single island.
                for (var guard = 0; guard < pads.Count + 4; ++guard)
                {
                    var sourceRoot = Find(parent, pads[0]);
                    if (pads.All(p => Find(parent, p) == sourceRoot)) break;
                    var path = Search(net, sourceRoot, owner, jumperEnd, parent, ct);
                    if (path is null)
                    {
                        ok = false;
                        break;
                    }
                    cost += path.Cost;
                    Commit(net, path, owner, jumperEnd, parent, wires);
                }
                if (!ok || pads.Select(p => Find(parent, p)).Distinct().Count() > 1) failed.Add(netName);
            }
            return new(wires, failed, cost);
        }

        private sealed record Step(int Hole, bool ViaJumper);

        private sealed record PathResult(List<Step> Steps, double Cost);

        // A* from every hole of the source island to any hole of another island of the net. A state is a hole and the
        // direction the trace came in (4: none, or after a jumper), so bends can cost extra.
        private PathResult? Search(int net, int sourceRoot, int[] owner, bool[] jumperEnd, int[] parent, CancellationToken ct)
        {
            var n = _cols * _rows;
            var sources = new List<int>();
            var goals = new List<GridPoint>();
            for (var i = 0; i < n; ++i)
            {
                if (owner[i] != net) continue;
                if (Find(parent, i) == sourceRoot) sources.Add(i);
                else goals.Add(Hole(i));
            }
            if (goals.Count == 0) return null;

            var g = new double[n * 5];
            Array.Fill(g, double.PositiveInfinity);
            var cameFrom = new int[n * 5];
            var viaJumper = new bool[n * 5];
            var closed = new bool[n * 5];
            var open = new PriorityQueue<int, double>();
            foreach (var s in sources)
            {
                var state = s * 5 + 4;
                g[state] = 0;
                cameFrom[state] = -1;
                open.Enqueue(state, Heuristic(Hole(s), goals));
            }

            var goalState = -1;
            var popped = 0;
            while (open.TryDequeue(out var state, out _))
            {
                if ((++popped & 4095) == 0) ct.ThrowIfCancellationRequested();
                if (closed[state]) continue;
                closed[state] = true;
                var hole = state / 5;
                var dir = state % 5;
                if (owner[hole] == net && Find(parent, hole) != sourceRoot)
                {
                    goalState = state;
                    break;
                }
                // A trace continues only into free holes (they become the net's as it passes) or the net's own.
                var p = Hole(hole);
                for (var d = 0; d < 4; ++d)
                {
                    var q = new GridPoint(p.X + Directions[d].Dx, p.Y + Directions[d].Dy);
                    if (q.X < 0 || q.Y < 0 || q.X >= _cols || q.Y >= _rows) continue;
                    var qi = Index(q);
                    if (owner[qi] != Free && owner[qi] != net) continue;
                    var stepCost = 1.0 + (dir != 4 && dir != d ? _options.TurnCost : 0);
                    Relax(state, qi * 5 + d, g[state] + stepCost, false, g, cameFrom, viaJumper, closed, open, goals);
                }
                // Not one jumper straight after another: both would end in this hole.
                if (_options.AllowJumpers && !viaJumper[state] && !_noJumperEnd[hole] && !jumperEnd[hole])
                {
                    for (var d = 0; d < 4; ++d)
                    {
                        var over = 0;
                        for (var len = 1; len <= _options.MaxJumperLength; ++len)
                        {
                            var q = new GridPoint(p.X + Directions[d].Dx * len, p.Y + Directions[d].Dy * len);
                            if (q.X < 0 || q.Y < 0 || q.X >= _cols || q.Y >= _rows) break;
                            var qi = Index(q);
                            if (_screw[qi]) break;
                            if (_body[qi]) ++over;
                            if (len < 2) continue;
                            if (_noJumperEnd[qi] || jumperEnd[qi]) continue;
                            if (owner[qi] != Free && owner[qi] != net) continue;
                            var c = _options.JumperCost + len * _options.JumperLengthCost + over * _options.JumperOverPartCost;
                            Relax(state, qi * 5 + 4, g[state] + c, true, g, cameFrom, viaJumper, closed, open, goals);
                        }
                    }
                }
            }
            if (goalState < 0) return null;

            var steps = new List<Step>();
            for (var s = goalState; s >= 0; s = cameFrom[s]) steps.Add(new(s / 5, viaJumper[s]));
            steps.Reverse();
            return new(steps, g[goalState]);
        }

        private void Relax(int from, int to, double cost, bool jumper, double[] g, int[] cameFrom, bool[] viaJumper, bool[] closed, PriorityQueue<int, double> open, List<GridPoint> goals)
        {
            if (closed[to] || cost >= g[to]) return;
            g[to] = cost;
            cameFrom[to] = from;
            viaJumper[to] = jumper;
            open.Enqueue(to, cost + Heuristic(Hole(to / 5), goals));
        }

        private static double Heuristic(GridPoint p, List<GridPoint> goals)
        {
            var best = int.MaxValue;
            foreach (var goal in goals) best = Math.Min(best, GridPoint.Manhattan(p, goal));
            // Long jumpers can cost a little less than a hole of trace per hole; keep the estimate nearly admissible.
            return best * 0.9;
        }

        private void Commit(int net, PathResult path, int[] owner, bool[] jumperEnd, int[] parent, List<BoardWire> wires)
        {
            var run = new List<GridPoint> { Hole(path.Steps[0].Hole) };
            for (var i = 1; i < path.Steps.Count; ++i)
            {
                var step = path.Steps[i];
                var prev = path.Steps[i - 1].Hole;
                if (step.ViaJumper)
                {
                    if (run.Count >= 2) wires.Add(Trace.FromHoles(default, run, WireOrigin.Auto));
                    wires.Add(new Jumper(default, Hole(prev), Hole(step.Hole), WireOrigin.Auto));
                    jumperEnd[prev] = true;
                    jumperEnd[step.Hole] = true;
                    run = [Hole(step.Hole)];
                }
                else
                {
                    run.Add(Hole(step.Hole));
                }
            }
            if (run.Count >= 2) wires.Add(Trace.FromHoles(default, run, WireOrigin.Auto));

            var first = path.Steps[0].Hole;
            foreach (var step in path.Steps)
            {
                owner[step.Hole] = net;
                Union(parent, first, step.Hole);
            }
        }

        private static int Find(int[] parent, int i)
        {
            var root = i;
            while (parent[root] != root) root = parent[root];
            while (parent[i] != root)
            {
                var next = parent[i];
                parent[i] = root;
                i = next;
            }
            return root;
        }

        private static void Union(int[] parent, int a, int b)
        {
            var ra = Find(parent, a);
            var rb = Find(parent, b);
            if (ra != rb) parent[rb] = ra;
        }
    }
}
