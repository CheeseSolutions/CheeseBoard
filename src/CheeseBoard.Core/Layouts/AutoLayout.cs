using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>Options of <see cref="AutoLayout"/>.</summary>
public sealed record AutoLayoutOptions
{
    /// <summary>How long to search. The cancellation token can also stop it early.</summary>
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The most place-and-route rounds (mainly for tests).</summary>
    public int MaxRounds { get; init; } = int.MaxValue;

    /// <summary>Placement moves tried in each round before routing; 0 scales them with the number of parts.</summary>
    public int MovesPerRound { get; init; }

    /// <summary>Parallel workers; 0 picks one per core but one, which is left to the rest of the computer (at most 8).</summary>
    public int Workers { get; init; }

    /// <summary>The random seed. With one worker and a round limit the search is reproducible.</summary>
    public int Seed { get; init; } = 2026;

    /// <summary>Allow jumpers when routing.</summary>
    public bool AllowJumpers { get; init; } = true;

    /// <summary>Net orderings the router tries per round.</summary>
    public int RouteAttempts { get; init; } = 6;

    /// <summary>The score of one unrouted net, in holes of wire.</summary>
    public double UnroutedPenalty { get; init; } = 250;

    /// <summary>The score of one jumper, in holes of wire.</summary>
    public double JumperPenalty { get; init; } = 20;

    /// <summary>The score of one link on a stripboard or wire on a breadboard, where they are the usual way, and of one track cut.</summary>
    public (double Link, double Cut) StripPenalties { get; init; } = (12, 3);

    /// <summary>The score of one via on a PCB.</summary>
    public double ViaPenalty { get; init; } = 2;

    /// <summary>The score per square hole of the area the parts span. Higher means more compact layouts.</summary>
    public double Compactness { get; init; } = 0.05;
}

/// <summary>How good a routed layout is: fewer unrouted nets, then a lower <see cref="Total"/>, is better.</summary>
/// <param name="UnroutedNets">Nets that are not complete (including nets of parts that did not fit).</param>
/// <param name="Jumpers">Jumpers (manual ones too).</param>
/// <param name="WireLength">The total length of traces and jumpers, in holes.</param>
/// <param name="Area">The area of the bounding box of all parts, in square holes.</param>
/// <param name="Total">The weighted total.</param>
public sealed record LayoutScore(int UnroutedNets, int Jumpers, double WireLength, double Area, double Total)
{
    /// <summary>Track cuts, on a stripboard.</summary>
    public int? Cuts { get; init; }

    /// <summary>Vias, on a PCB.</summary>
    public int? Vias { get; init; }

    /// <summary>
    /// Whether this score beats <paramref name="other"/>: fewer unrouted nets first, however much wire the other saves, then
    /// the lower total.
    /// </summary>
    public bool IsBetterThan(LayoutScore other) =>
        UnroutedNets != other.UnroutedNets ? UnroutedNets < other.UnroutedNets : Total < other.Total - 1e-9;

    /// <summary>A short summary for people.</summary>
    public string Summary =>
        (UnroutedNets == 0 ? "all nets routed" : string.Create(CultureInfo.InvariantCulture, $"{UnroutedNets} net(s) unrouted"))
        + string.Create(CultureInfo.InvariantCulture, $", {Jumpers} {(Cuts is null && Vias is null ? "jumper(s)" : "link(s)")}, {WireLength:0} holes of wire") + (Cuts is { } cuts ? string.Create(CultureInfo.InvariantCulture, $", {cuts} cut(s)") : "") + (Vias is { } vias ? string.Create(CultureInfo.InvariantCulture, $", {vias} via(s)") : "");

    public override string ToString() => Summary;
}

/// <summary>A progress report of a running <see cref="AutoLayout"/> search.</summary>
/// <param name="Round">Rounds finished so far.</param>
/// <param name="Elapsed">The time since the start.</param>
/// <param name="Best">The best layout so far, placed and routed.</param>
/// <param name="BestScore">Its score.</param>
/// <param name="Improved">True if this report carries a new best layout.</param>
public sealed record AutoLayoutProgress(int Round, TimeSpan Elapsed, Layout Best, LayoutScore BestScore, bool Improved);

/// <summary>The outcome of an <see cref="AutoLayout"/> search.</summary>
/// <param name="Layout">The best layout, placed and routed (the input layout with the placements and wires below).</param>
/// <param name="Placements">
/// The placements of the parts the search moved or placed; apply them with <see cref="LayoutEdits.SetPlacements"/>.
/// </param>
/// <param name="Wires">Every autorouted wire of the best layout; apply them with <see cref="LayoutEdits.ReplaceAutoWires"/>.</param>
/// <param name="Score">Its score.</param>
/// <param name="InitialScore">The score of the starting layout (unplaced parts quick placed, then routed).</param>
/// <param name="Rounds">Place-and-route rounds made.</param>
/// <param name="Elapsed">How long the search took.</param>
public sealed record AutoLayoutResult(Layout Layout, IReadOnlyDictionary<ComponentId, BoardPlacement> Placements, ImmutableArray<BoardWire> Wires,
    LayoutScore Score, LayoutScore InitialScore, int Rounds, TimeSpan Elapsed);

/// <summary>
/// Auto everything: searches for a placement that routes well. Each round perturbs the best layout so far by simulated
/// annealing on a fast estimate (air wire length and crossings, spacing, compactness), routes it with the
/// <see cref="Autorouter"/> and scores the real result (unrouted nets, jumpers, wire length, area). The search runs on
/// several cores until the time limit or cancellation. Locked parts and parts with manual wiring stay where they are;
/// manual wires are kept, autorouted ones redone.
/// </summary>
public static class AutoLayout
{
    /// <summary>Runs the search. Cancelling stops it and returns the best layout so far (it does not throw).</summary>
    /// <exception cref="ArgumentException">The project has no such layout.</exception>
    public static AutoLayoutResult Run(Project project, ElementId layout, AutoLayoutOptions? options = null, IProgress<AutoLayoutProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new AutoLayoutOptions();
        var clock = Stopwatch.StartNew();
        var netlist = SchematicNetlist.Compute(project);
        var start = OffScrews(project, Autorouter.RipUp(project, PlaceableParts.LayoutOf(project, layout), netlist, null));
        var model = new Model(project, start, netlist, options);
        var placed = QuickPlacer.Place(project, start, netlist, model.MovableComponents);
        var initialPlacements = model.Placements(placed);
        model.SetMovable(initialPlacements);

        Candidate initial;
        try
        {
            initial = model.RouteAndScore(initialPlacements, options.Seed, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Not even the first routing finished: the quick placement, unrouted.
            var unrouted = model.Apply(initialPlacements, []);
            initial = new(initialPlacements, unrouted, [], model.Score(unrouted));
        }
        // Big circuits need long rounds to settle: routing a half-settled placement only costs time.
        // On a breadboard the estimate is close to what the router makes of it: longer annealing pays there.
        var moves = options.MovesPerRound > 0 ? options.MovesPerRound
            : model.Columns is null ? Math.Clamp(model.MovableCount * 1000, 4000, 50000) : Math.Clamp(model.MovableCount * 3500, 10000, 150000);
        var best = initial;
        var gate = new object();
        var rounds = 0;
        var workers = options.Workers > 0 ? options.Workers : Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
        if (model.MovableCount == 0) workers = 0;
        progress?.Report(new(0, clock.Elapsed, best.Layout, best.Score, Improved: true));

        bool KeepGoing() => !cancellationToken.IsCancellationRequested && clock.Elapsed < options.TimeLimit && Volatile.Read(ref rounds) < options.MaxRounds;

        void Work(int worker)
        {
            var rng = new Random(unchecked(options.Seed + worker * 7919));
            var annealer = new Annealer(model, rng);
            while (KeepGoing())
            {
                Candidate from;
                lock (gate) from = best;
                // Mostly refine the best layout gently; sometimes shake it up to escape local minima.
                var temperature = rng.NextDouble() switch
                {
                    < 0.45 => 0.4,
                    < 0.75 => 1.5,
                    < 0.92 => 4,
                    _ => 12,
                };
                var placements = annealer.Anneal(from.Placements, temperature, moves, cancellationToken);
                if (cancellationToken.IsCancellationRequested) break;
                Candidate candidate;
                try
                {
                    candidate = model.RouteAndScore(placements, rng.Next(), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                var round = Interlocked.Increment(ref rounds);
                var improved = false;
                lock (gate)
                {
                    if (candidate.Score.IsBetterThan(best.Score))
                    {
                        best = candidate;
                        improved = true;
                    }
                }
                if (improved || round % 4 == 0)
                {
                    Candidate snapshot;
                    lock (gate) snapshot = best;
                    progress?.Report(new(round, clock.Elapsed, snapshot.Layout, snapshot.Score, improved));
                }
            }
        }

        // On a thread of its own, where the system knows priorities: whoever waits for the search still has a usable computer.
        void WorkAside(int worker)
        {
            var thread = Thread.CurrentThread;
            // Told to stop, it has to run to notice: on a busy Windows a low priority waits about 4 s for its turn. Set up
            // before it slows down, for the same reason.
            using var hurry = cancellationToken.Register(() => thread.Priority = ThreadPriority.Normal);
            if (!cancellationToken.IsCancellationRequested) thread.Priority = ThreadPriority.BelowNormal;
            Work(worker);
        }

        if (workers == 1) Work(0);
        else if (workers > 1) Task.WaitAll([.. Enumerable.Range(0, workers).Select(w => Task.Factory.StartNew(() => WorkAside(w), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))]);

        return new(best.Layout, model.MovedPlacements(best.Placements), best.Wires, best.Score, initial.Score, rounds, clock.Elapsed);
    }

    // Parts in a screw's way go back to the tray, to be placed anew.
    private static Layout OffScrews(Project project, Layout layout)
    {
        var screws = PlaceableParts.Screws(layout);
        if (screws.Length == 0) return layout;
        var wired = layout.Wires.Where(w => w is not MountingHole).SelectMany(w => w.Holes).ToHashSet();
        var off = BoardAnalysis.PlacedParts(project, layout)
            .Where(p => !p.Locked && !p.Pads.Any(pad => wired.Contains(pad.Hole)) && p.Spaces.Any(b => Array.Exists(screws, s => s.IsUnder(b))))
            .Select(p => p.Component.Id).ToHashSet();
        return layout with { Parts = [.. layout.Parts.Select(p => off.Contains(p.Component) ? p with { Placement = null } : p)] };
    }

    private sealed record Candidate(BoardPlacement?[] Placements, Layout Layout, ImmutableArray<BoardWire> Wires, LayoutScore Score);

    /// <summary>The fixed data of a search: parts, their footprints and nets, and which parts may move.</summary>
    private sealed class Model
    {
        private readonly Project _project;
        private readonly Layout _start;
        private readonly Netlist _netlist;
        private readonly AutoLayoutOptions _options;
        private readonly List<PlaceablePart> _parts;

        public Model(Project project, Layout start, Netlist netlist, AutoLayoutOptions options)
        {
            _project = project;
            _start = start;
            _netlist = netlist;
            _options = options;
            Board = start.Board;
            if (start.Kind == LayoutKind.Breadboard)
            {
                Columns = [];
                var pieces = BoardConductors.Of(start).Pieces;
                for (var i = 0; i < pieces.Count; ++i)
                {
                    foreach (var hole in pieces[i].Where(h => Breadboard.IsTerminal(h.Y))) Columns[hole] = i;
                }
            }
            _parts = PlaceableParts.Split(PlaceableParts.Collect(project, start, netlist));
            var manualHoles = start.Wires.Where(w => w.Origin == WireOrigin.Manual && w is not MountingHole).SelectMany(w => w.Holes).ToHashSet();
            ManualHoles = manualHoles;
            Screws = PlaceableParts.Screws(start);
            var netIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            Pads = new GridPoint[_parts.Count][];
            PadNets = new int[_parts.Count][];
            Covered = [.. _parts.Select(p => p.Covered(default).ToArray())];
            Bounds = new Rect2[_parts.Count];
            Movable = new bool[_parts.Count];
            AtEdge = [.. _parts.Select(p => IsForEdge(p.Footprint))];
            var movable = new HashSet<ComponentId>();
            for (var i = 0; i < _parts.Count; ++i)
            {
                var part = _parts[i];
                Pads[i] = [.. part.Footprint.Pads.Select(p => p.Offset)];
                PadNets[i] = [.. part.PadNets.Select(net => net is null ? -1 : netIndex.TryGetValue(net, out var ni) ? ni : netIndex[net] = netIndex.Count)];
                Bounds[i] = part.Footprint.Bounds;
                var wired = part.Placement is { } pl && Pads[i].Any(o => manualHoles.Contains(pl.Apply(o)));
                if (!part.Locked && !wired)
                {
                    Movable[i] = true;
                    movable.Add(part.Component);
                }
            }
            Fronts = [.. _parts.Select(p => p.Footprint.Front)];
            Shafts = [.. Enumerable.Range(0, _parts.Count).Where(i => _parts[i].Footprint.Overhang is not null).Select(i => (i, _parts[i].Footprint.Overhang!.Value))];
            BlocksShaft = [.. _parts.Select(p => p.Footprint.BlocksShaft)];
            NetCount = netIndex.Count;
            NetPads = [.. Enumerable.Range(0, NetCount).Select(n => Enumerable.Range(0, _parts.Count).SelectMany(i => Enumerable.Range(0, PadNets[i].Length).Where(k => PadNets[i][k] == n).Select(k => (i, k))).ToArray())];
            var (plus, minus) = Breadboard.RailNets(netlist.Nets.Select(n => (n.Name, n.Pins.Length)));
            RailNets = [.. ((string?[])[plus, minus]).OfType<string>().Where(netIndex.ContainsKey).Select(n => netIndex[n])];
            if (plus is not null && netIndex.TryGetValue(plus, out var plusNet)) PlusNet = plusNet;
            if (Columns is not null)
            {
                // A lead of ground or the supply may go straight into its rail, as people do.
                RailHoles = [];
                for (var x = 0; x < Board.Columns; ++x)
                {
                    foreach (var y in Breadboard.RailRows)
                    {
                        var hole = new GridPoint(x, y);
                        if (Breadboard.HasHole(Board.Columns, hole) && (Breadboard.IsPlus(y) ? plus : minus) is { } rail && netIndex.TryGetValue(rail, out var net)) RailHoles[hole] = net;
                    }
                }
            }
            MovableComponents = movable;
        }

        public BoardSpec Board { get; }

        public bool Strips => _start.Kind == LayoutKind.Stripboard;

        /// <summary>The half column of each hole on a breadboard (rails and gaps have none); null on other boards.</summary>
        public Dictionary<GridPoint, int>? Columns { get; }

        /// <summary>The net of a breadboard's + rails, or -1.</summary>
        public int PlusNet { get; } = -1;

        /// <summary>Each net's leads: the part and the index of its pad.</summary>
        public (int Part, int Pad)[][] NetPads { get; }

        /// <summary>The rail holes of a breadboard whose rail has a net, and that net; null on other boards.</summary>
        public Dictionary<GridPoint, int>? RailHoles { get; }

        /// <summary>The nets a breadboard's rails are for: each half column takes one wire to them, wherever it is.</summary>
        public HashSet<int> RailNets { get; }

        /// <summary>The holes under each part, in its own frame.</summary>
        public GridPoint[][] Covered { get; }

        /// <summary>Holes of manual wires: a lead there would join whatever the wire carries.</summary>
        public HashSet<GridPoint> ManualHoles { get; }

        /// <summary>Screw holes: no part goes under a head.</summary>
        public MountingHole[] Screws { get; }

        public GridPoint[][] Pads { get; }

        public int[][] PadNets { get; }

        public Rect2[] Bounds { get; }

        public bool[] Movable { get; }

        /// <summary>Parts that leads or cables go off the board from: they belong at its edge.</summary>
        public bool[] AtEdge { get; }

        /// <summary>The side of each part that faces out over the edge, in its own frame.</summary>
        public GridPoint?[] Fronts { get; }

        /// <summary>The parts with a shaft over the board, and its space in their own frame.</summary>
        public (int Part, Rect2 Space)[] Shafts { get; }

        /// <summary>The parts that may not be under a shaft.</summary>
        public bool[] BlocksShaft { get; }

        /// <summary>Whether a part is a wire of the same off-board part as the one before it.</summary>
        public bool FollowsWire(int part) => _parts[part].Lead > 0;

        private static bool IsForEdge(Footprint footprint) =>
            footprint.IsWires || footprint.Front is not null || footprint.Id.StartsWith("terminal-", StringComparison.Ordinal);

        public int NetCount { get; }

        // A breadboard is there anyway, and easier to build on with room round the parts.
        public double Compactness => Columns is null ? _options.Compactness : _options.Compactness / 5;

        public HashSet<ComponentId> MovableComponents { get; }

        public int[] MovableIndices { get; private set; } = [];

        public int MovableCount => MovableIndices.Length;

        public int PartCount => _parts.Count;

        /// <summary>Every part's placement: as it was, or as the quick placer put it.</summary>
        public BoardPlacement?[] Placements(Dictionary<ComponentId, BoardPlacement> placed) =>
            [.. _parts.Select(p => !placed.TryGetValue(p.Component, out var at) ? p.Placement
                : p.Lead is { } lead ? new BoardPlacement(lead == 0 ? at.Position : at.Apply(at.Leads!.Value[lead - 1])) : at)];

        /// <summary>After the unplaced parts got a first spot; parts that still did not fit stay out of the search.</summary>
        public void SetMovable(BoardPlacement?[] placements) =>
            MovableIndices = [.. Enumerable.Range(0, PartCount).Where(i => Movable[i] && placements[i] is not null)];

        /// <summary>The placements of the movable parts.</summary>
        public Dictionary<ComponentId, BoardPlacement> MovedPlacements(BoardPlacement?[] placements)
        {
            var moved = MovableIndices.Select(i => _parts[i].Component).ToHashSet();
            return PlaceableParts.Join(_parts, i => placements[i]).Where(p => moved.Contains(p.Key)).ToDictionary();
        }

        public Rect2 BoundsAt(int part, BoardPlacement placement) => placement.Apply(Bounds[part]);

        public bool InsideBoard(Rect2 r) => PlaceableParts.InsideBoard(r, Board);

        /// <summary>The start layout with the placements and the manual wires plus the given auto wires.</summary>
        public Layout Apply(BoardPlacement?[] placements, ImmutableArray<BoardWire> autoWires)
        {
            var layout = _start;
            foreach (var (component, p) in PlaceableParts.Join(_parts, i => placements[i]))
            {
                if (!MovableComponents.Contains(component)) continue;
                layout = layout.WithPart((layout.Find(component) ?? new(component, null, null)) with { Placement = p });
            }
            return layout with { Wires = [.. _start.Wires.Where(w => w.Origin == WireOrigin.Manual), .. autoWires] };
        }

        public Candidate RouteAndScore(BoardPlacement?[] placements, int seed, CancellationToken ct)
        {
            var placed = Apply(placements, []);
            var routing = Autorouter.Route(_project, placed, _netlist, new AutorouteOptions
            {
                AllowJumpers = _options.AllowJumpers,
                Attempts = _options.RouteAttempts,
                Seed = seed,
            }, null, ct);
            var routed = placed with { Wires = [.. placed.Wires, .. routing.Wires] };
            return new(placements, routed, routing.Wires, Score(routed));
        }

        public LayoutScore Score(Layout layout)
        {
            var analysis = BoardAnalysis.Analyze(_project, layout, _netlist);
            var unrouted = analysis.Nets.Count(n => !n.IsComplete);
            var jumpers = 0;
            var vias = 0;
            var length = 0.0;
            foreach (var wire in layout.Wires)
            {
                switch (wire)
                {
                    case Trace t:
                        length += t.Length;
                        break;
                    case PcbTrack track:
                        length += track.Length;
                        break;
                    case Via:
                        ++vias;
                        break;
                    case Jumper j:
                        length += j.Length;
                        ++jumpers;
                        break;
                }
            }
            var blocked = analysis.Placed.Where(p => p.Footprint.Overhang is not null).Sum(p =>
                analysis.Placed.Count(o => o != p && o.Footprint.BlocksShaft && o.Bodies.Any(b => b.Overlaps(p.Placement.Apply(p.Footprint.Overhang!.Value)))));
            var spread = 0.0;
            foreach (var part in analysis.Placed.Where(p => p.Footprint.IsWires))
            {
                var holes = part.Pads.Select(p => p.Hole).ToList();
                for (var i = 1; i < holes.Count; ++i) spread += GridPoint.Manhattan(holes[i - 1], holes[i]);
            }
            Rect2? span = null;
            foreach (var part in analysis.Placed)
            {
                var b = part.Placement.Apply(part.Footprint.Bounds);
                span = span is { } s ? s.Union(b) : b;
            }
            // Jumpers lie on top: over a part they are in its way.
            var over = layout.Wires.OfType<Jumper>().Sum(j => analysis.Placed.Count(p => p.Bodies.Any(b => LayoutQuality.Crosses(j, b))));
            // On a breadboard, long wires and wires that cross make it hard to follow: they count beyond their length.
            var untidy = 0.0;
            if (Columns is not null)
            {
                var quality = LayoutQuality.Measure(_project, layout, _netlist);
                untidy = (quality.Crossings * BreadboardCrossingCost) + layout.Wires.OfType<Jumper>().Where(j => j.A.X != j.B.X && j.A.Y != j.B.Y).Sum(j => BreadboardSlopingCost + j.Length) + layout.Wires.OfType<Jumper>().Sum(j => j.Length * j.Length * BreadboardLengthSquaredCost);
            }
            var area = span is { } a ? a.Width * a.Height : 0;
            var inside = span is { } whole ? analysis.Placed.Where(p => IsForEdge(p.Footprint)).Sum(p => p.Spaces.Sum(b => DistanceToEdge(b, whole, p.Placement, p.Footprint.Front) * (p.Footprint.Front is null ? 1 : PlaceableParts.FrontCost / EdgeCost))) : 0;
            int? cuts = Strips ? layout.Wires.Count(w => w is TrackCut) : null;
            var wiring = cuts is { } c ? (jumpers * _options.StripPenalties.Link) + (c * _options.StripPenalties.Cut) : jumpers * (Columns is null ? _options.JumperPenalty : _options.StripPenalties.Link);
            var total = unrouted * _options.UnroutedPenalty + wiring + (vias * _options.ViaPenalty) + length + area * Compactness + over * (Columns is null ? OverPartCost : OverPartOnBreadboardCost) + inside * EdgeCost + spread * PlaceableParts.SiblingCost + blocked * PlaceableParts.BlockedShaftCost + untidy;
            return new(unrouted, jumpers, length, area, total) { Cuts = cuts, Vias = _start.Kind == LayoutKind.Pcb ? vias : null };
        }
    }

    // What each hole between an off-board part's pads and the edge of the layout costs.
    private const double EdgeCost = 3;

    // What a jumper over a part's body costs; a breadboard's wires arch, and there are many.
    private const double OverPartCost = 15;
    private const double OverPartOnBreadboardCost = 10;
    private const double BreadboardCrossingCost = 3;
    private const double BreadboardLengthSquaredCost = 0.1;
    private const double BreadboardSlopingCost = 4;

    private static double DistanceToEdge(Rect2 r, Rect2 whole, BoardPlacement placement, GridPoint? front) =>
        front is { } way ? PlaceableParts.ToEdge(r, whole, placement.Rotation.Apply(way)) :
        Math.Min(Math.Min(r.Min.X - whole.Min.X, whole.Max.X - r.Max.X), Math.Min(r.Min.Y - whole.Min.Y, whole.Max.Y - r.Max.Y));

    /// <summary>Simulated annealing on a fast placement estimate. Not thread-safe: one per worker.</summary>
    private sealed class Annealer(Model model, Random rng)
    {
        private const double CrossingCost = 4;
        private const double CrowdingCost = 1.5;

        private readonly List<GridPoint>[] _netHoles = [.. Enumerable.Range(0, model.NetCount).Select(_ => new List<GridPoint>())];
        private readonly List<(GridPoint A, GridPoint B, int Net)> _edges = [];
        private BoardPlacement?[] _current = [];
        private Rect2[] _bounds = [];

        public BoardPlacement?[] Anneal(BoardPlacement?[] start, double temperature, int moves, CancellationToken ct)
        {
            _current = (BoardPlacement?[])start.Clone();
            _bounds = new Rect2[_current.Length];
            for (var i = 0; i < _current.Length; ++i)
            {
                if (_current[i] is { } p) _bounds[i] = model.BoundsAt(i, p);
            }
            if (model.MovableCount == 0) return _current;

            var cost = Cost();
            var bestCost = cost;
            var best = (BoardPlacement?[])_current.Clone();
            var span = Math.Max(model.Board.Columns, model.Board.Rows);
            for (var step = 0; step < moves; ++step)
            {
                if ((step & 255) == 0 && ct.IsCancellationRequested) break;
                var progress = (double)step / moves;
                var t = temperature * Math.Pow(0.02, progress);
                var radius = Math.Max(1, (int)Math.Round(span * 0.35 * Math.Min(1, t / 4) * (1 - progress) + 1));

                if (model.Columns is not null && rng.NextDouble() < BlockMoves)
                {
                    if (MoveBlock(t, ref cost) && cost < bestCost - 1e-9)
                    {
                        bestCost = cost;
                        best = (BoardPlacement?[])_current.Clone();
                    }
                    continue;
                }

                var a = model.MovableIndices[rng.Next(model.MovableCount)];
                var oldA = _current[a]!.Value;
                var b = -1;
                BoardPlacement oldB = default;
                BoardPlacement newA;
                BoardPlacement newB = default;
                var kind = rng.NextDouble();
                // A single wire has nothing to turn.
                if (kind < JoinMoves && Join(a, oldA) is { } joined)
                {
                    newA = joined;
                }
                else if (kind < JoinMoves + CentreMoves && Centre(a, oldA, radius) is { } centred)
                {
                    newA = centred;
                }
                else if (kind < 0.6 || (kind < 0.8 && model.Pads[a].Length == 1))
                {
                    newA = oldA with { Position = oldA.Position + new GridPoint(rng.Next(-radius, radius + 1), rng.Next(-radius, radius + 1)) };
                }
                else if (kind < 0.8 || model.MovableCount < 2)
                {
                    newA = RotateAroundCentre(a, oldA, rng.Next(2) == 0);
                }
                else
                {
                    do b = model.MovableIndices[rng.Next(model.MovableCount)]; while (b == a);
                    oldB = _current[b]!.Value;
                    newA = MoveCentreTo(a, oldA, _bounds[b].Center);
                    newB = MoveCentreTo(b, oldB, _bounds[a].Center);
                }
                if (newA == oldA && b < 0) continue;

                var oldBoundsA = _bounds[a];
                var oldBoundsB = b >= 0 ? _bounds[b] : default;
                Set(a, newA);
                if (b >= 0) Set(b, newB);
                if (IsValid(a) && (b < 0 || IsValid(b)))
                {
                    var next = Cost();
                    var delta = next - cost;
                    if (delta <= 0 || rng.NextDouble() < Math.Exp(-delta / Math.Max(t, 1e-6)))
                    {
                        cost = next;
                        if (cost < bestCost - 1e-9)
                        {
                            bestCost = cost;
                            best = (BoardPlacement?[])_current.Clone();
                        }
                        continue;
                    }
                }
                _current[a] = oldA;
                _bounds[a] = oldBoundsA;
                if (b >= 0)
                {
                    _current[b] = oldB;
                    _bounds[b] = oldBoundsB;
                }
            }
            // At a low temperature the end state is good; at a high one, return the best seen.
            return temperature < 1 ? best : (BoardPlacement?[])_current.Clone();
        }

        // Moves that put a lead where another lead of its net is joined to it without a wire.
        private const double JoinMoves = 0.25;

        // The part moved (and sometimes turned) so that one of its leads lands where another lead of its net is joined to it
        // without a wire: in the same half column of a breadboard, on the same strip, or next to it on a perfboard.
        private BoardPlacement? Join(int part, BoardPlacement placement)
        {
            var pads = model.PadNets[part];
            var k = rng.Next(pads.Length);
            if (pads[k] < 0) return null;
            var others = model.NetPads[pads[k]];
            if (others.Length < 2) return null;
            var (other, pad) = others[rng.Next(others.Length)];
            if (other == part || _current[other] is not { } there) return null;
            var target = there.Apply(model.Pads[other][pad]);
            if (rng.Next(3) == 0) placement = placement with { Rotation = rng.Next(2) == 0 ? placement.Rotation.Clockwise() : placement.Rotation.CounterClockwise() };
            GridPoint spot;
            if (model.Columns is not null)
            {
                var top = target.Y >= Breadboard.LowerRow ? Breadboard.LowerRow : Breadboard.UpperRow;
                spot = new(target.X, top + rng.Next(Breadboard.HalfRows));
            }
            else if (model.Strips)
            {
                spot = target with { X = target.X + rng.Next(-4, 5) };
            }
            else
            {
                spot = target + new GridPoint(rng.Next(-1, 2), rng.Next(-1, 2));
            }
            if (spot == target) return null;
            return placement with { Position = placement.Position + (spot - placement.Apply(model.Pads[part][k])) };
        }

        // On a breadboard, the order of the parts along it is most of a layout: moves of a stretch of it elsewhere.
        private const double BlockMoves = 0.08;
        private readonly List<int> _moved = [];
        private readonly List<BoardPlacement> _was = [];

        // Takes the parts in a stretch of columns and puts them elsewhere along the board, the parts in between shifting
        // over to make room; sometimes mirrored. Kept by the usual annealing rule; false if not kept.
        private bool MoveBlock(double t, ref double cost)
        {
            var (low, high) = (int.MaxValue, int.MinValue);
            foreach (var i in model.MovableIndices)
            {
                var c = (int)Math.Floor(_bounds[i].Center.X);
                (low, high) = (Math.Min(low, c), Math.Max(high, c));
            }
            if (high - low < 4) return false;
            var width = rng.Next(2, Math.Min(18, high - low) + 1);
            var from = rng.Next(low, high - width + 2);
            var to = from + width;
            // Where the block goes: its left end at 'at', the parts between moving by its width the other way.
            var at = rng.Next(low, high + 2);
            if (at >= from && at <= to) return false;
            var mirror = rng.Next(4) == 0;
            _moved.Clear();
            _was.Clear();
            for (var i = 0; i < _current.Length; ++i)
            {
                if (_current[i] is not { } p) continue;
                var c = (int)Math.Floor(_bounds[i].Center.X);
                var affected = (c >= from && c < to) || (at > to && c >= to && c < at) || (at < from && c >= at && c < from);
                if (!affected) continue;
                if (!model.Movable[i]) return false;
                _moved.Add(i);
                _was.Add(p);
            }
            if (_moved.Count == 0) return false;
            for (var k = 0; k < _moved.Count; ++k)
            {
                var i = _moved[k];
                var p = _was[k];
                var c = (int)Math.Floor(_bounds[i].Center.X);
                var inBlock = c >= from && c < to;
                var shift = inBlock ? (at > to ? at - to : at - from) : at > to ? -width : width;
                var moved = p with { Position = p.Position + new GridPoint(shift, 0) };
                if (inBlock && mirror)
                {
                    // Mirrored in the block: the centre goes to the other side, the part turned half round.
                    var turned = moved with { Rotation = moved.Rotation.Clockwise().Clockwise() };
                    var centre = model.BoundsAt(i, moved).Center;
                    var target = new Vec2((2 * (from + shift)) + width - centre.X, centre.Y);
                    moved = MoveCentreTo(i, turned, target);
                }
                Set(i, moved);
            }
            var valid = true;
            foreach (var i in _moved)
            {
                if (!IsValid(i))
                {
                    valid = false;
                    break;
                }
            }
            if (valid)
            {
                var next = Cost();
                var delta = next - cost;
                if (delta <= 0 || rng.NextDouble() < Math.Exp(-delta / Math.Max(t, 1e-6)))
                {
                    cost = next;
                    return true;
                }
            }
            for (var k = 0; k < _moved.Count; ++k) Set(_moved[k], _was[k]);
            return false;
        }

        // Moves of a part to the middle of the leads it connects to.
        private const double CentreMoves = 0.1;

        // The part moved to the middle of the other leads of its nets, give or take a little.
        private BoardPlacement? Centre(int part, BoardPlacement placement, int radius)
        {
            var (sum, count) = (Vec2.Zero, 0);
            foreach (var net in model.PadNets[part])
            {
                if (net < 0) continue;
                foreach (var (other, pad) in model.NetPads[net])
                {
                    if (other == part || _current[other] is not { } there) continue;
                    var hole = there.Apply(model.Pads[other][pad]);
                    sum += new Vec2(hole.X, hole.Y);
                    ++count;
                }
            }
            if (count == 0) return null;
            var jitter = Math.Max(1, radius / 3);
            return MoveCentreTo(part, placement, (sum / count) + new Vec2(rng.Next(-jitter, jitter + 1), rng.Next(-jitter, jitter + 1)));
        }

        private void Set(int part, BoardPlacement placement)
        {
            _current[part] = placement;
            _bounds[part] = model.BoundsAt(part, placement);
        }

        private BoardPlacement RotateAroundCentre(int part, BoardPlacement placement, bool clockwise)
        {
            var rotated = placement with { Rotation = clockwise ? placement.Rotation.Clockwise() : placement.Rotation.CounterClockwise() };
            return MoveCentreTo(part, rotated, _bounds[part].Center);
        }

        private BoardPlacement MoveCentreTo(int part, BoardPlacement placement, Vec2 centre)
        {
            var c = model.BoundsAt(part, placement).Center;
            return placement with { Position = placement.Position + (centre - c).Round() };
        }

        private bool IsValid(int part)
        {
            var r = _bounds[part];
            if (!model.InsideBoard(r)) return false;
            foreach (var screw in model.Screws)
            {
                if (screw.IsUnder(r)) return false;
            }
            if (model.ManualHoles.Count > 0 && _current[part] is { } at)
            {
                foreach (var pad in model.Pads[part])
                {
                    if (model.ManualHoles.Contains(at.Apply(pad))) return false;
                }
            }
            if (model.Columns is { } columns && _current[part] is { } spot)
            {
                for (var k = 0; k < model.Pads[part].Length; ++k)
                {
                    var hole = spot.Apply(model.Pads[part][k]);
                    if (!columns.ContainsKey(hole) && !(model.RailHoles!.TryGetValue(hole, out var rail) && rail == model.PadNets[part][k])) return false;
                }
            }
            for (var i = 0; i < _current.Length; ++i)
            {
                if (i != part && _current[i] is not null && _bounds[i].Overlaps(r)) return false;
            }
            return true;
        }

        // Air wire length (a Manhattan spanning tree per net), crossings between air wires of different nets, crowding
        // (parts closer than one free row of holes) and the spanned area.
        private double Cost()
        {
            foreach (var list in _netHoles) list.Clear();
            _edges.Clear();
            Rect2? span = null;
            for (var i = 0; i < _current.Length; ++i)
            {
                if (_current[i] is not { } p) continue;
                span = span is { } s ? s.Union(_bounds[i]) : _bounds[i];
                var pads = model.Pads[i];
                var nets = model.PadNets[i];
                for (var k = 0; k < pads.Length; ++k)
                {
                    if (nets[k] >= 0) _netHoles[nets[k]].Add(p.Apply(pads[k]));
                }
            }

            var cost = model.Columns is { } columns ? ColumnCost(columns) : model.Strips ? StripCost() : 0.0;
            if (!model.Strips && model.Columns is null)
            {
                for (var n = 0; n < _netHoles.Length; ++n) cost += Mst(n);
            }

            var crossings = 0;
            for (var i = 0; i < _edges.Count; ++i)
            {
                for (var j = i + 1; j < _edges.Count; ++j)
                {
                    if (_edges[i].Net != _edges[j].Net && LayoutQuality.Cross(_edges[i].A, _edges[i].B, _edges[j].A, _edges[j].B)) ++crossings;
                }
            }
            cost += crossings * CrossingCost;
            var reach = model.Columns is null ? 0.5 : 1;

            for (var i = 0; i < _current.Length; ++i)
            {
                if (_current[i] is null) continue;
                var a = _bounds[i].Inflate(reach);
                for (var j = i + 1; j < _current.Length; ++j)
                {
                    if (_current[j] is null) continue;
                    var b = _bounds[j].Inflate(reach);
                    var w = Math.Min(a.Max.X, b.Max.X) - Math.Max(a.Min.X, b.Min.X);
                    var h = Math.Min(a.Max.Y, b.Max.Y) - Math.Max(a.Min.Y, b.Min.Y);
                    if (w > 1e-6 && h > 1e-6) cost += CrowdingCost * Math.Max(w, h);
                }
            }

            if (span is { } area)
            {
                cost += area.Width * area.Height * model.Compactness;
                for (var i = 0; i < _current.Length; ++i)
                {
                    if (model.AtEdge[i] && _current[i] is { } at) cost += DistanceToEdge(_bounds[i], area, at, model.Fronts[i]) * (model.Fronts[i] is null ? EdgeCost : PlaceableParts.FrontCost);
                    if (model.FollowsWire(i) && _current[i] is { } wire && _current[i - 1] is { } before) cost += GridPoint.Manhattan(wire.Position, before.Position) * PlaceableParts.SiblingCost;
                }
            }
            foreach (var (part, space) in model.Shafts)
            {
                if (_current[part] is not { } at) continue;
                var shaft = at.Apply(space);
                for (var i = 0; i < _current.Length; ++i)
                {
                    if (i != part && model.BlocksShaft[i] && _current[i] is not null && _bounds[i].Overlaps(shaft)) cost += PlaceableParts.BlockedShaftCost;
                }
            }
            return cost;
        }

        // On strips: a link for every piece of strip a net has beyond the first, a cut between nets that share a strip; leads
        // of two nets side by side can never be told apart, and a piece with no free hole takes no link.
        private double StripCost()
        {
            var rows = _rows ??= [.. Enumerable.Range(0, model.Board.Rows).Select(_ => new List<(int X, int Net)>())];
            foreach (var row in rows) row.Clear();
            var (runs, low, high) = (new int[_netHoles.Length], new int[_netHoles.Length], new int[_netHoles.Length]);
            Array.Fill(low, int.MaxValue);
            Array.Fill(high, -1);
            var alone = -2;
            for (var i = 0; i < _current.Length; ++i)
            {
                if (_current[i] is not { } p) continue;
                for (var k = 0; k < model.Pads[i].Length; ++k)
                {
                    var hole = p.Apply(model.Pads[i][k]);
                    if (hole.Y >= 0 && hole.Y < rows.Length) rows[hole.Y].Add((hole.X, model.PadNets[i][k] is >= 0 and var net ? net : --alone));
                }
            }
            var (cost, cramped) = (0.0, new List<int>());
            for (var y = 0; y < rows.Length; ++y)
            {
                var row = rows[y];
                row.Sort();
                for (var i = 0; i < row.Count;)
                {
                    var (net, end) = (row[i].Net, i + 1);
                    while (end < row.Count && row[end].Net == net) ++end;
                    var left = i == 0 ? row[i].X : row[i].X - row[i - 1].X - 2;
                    var right = end == row.Count ? model.Board.Columns - 1 - row[end - 1].X : row[end].X - row[end - 1].X - 2;
                    if (end < row.Count) cost += right < -1 ? 120 : right < 0 ? 60 : 1.5;
                    if (net >= 0)
                    {
                        ++runs[net];
                        (low[net], high[net]) = (Math.Min(low[net], y), Math.Max(high[net], y));
                        if (Math.Max(0, left) + Math.Max(0, right) + (row[end - 1].X - row[i].X + 1 - (end - i)) == 0) cramped.Add(net);
                    }
                    i = end;
                }
            }
            for (var n = 0; n < runs.Length; ++n)
            {
                if (runs[n] > 1) cost += ((runs[n] - 1) * 7) + ((high[n] - low[n]) * 0.4);
            }
            foreach (var net in cramped)
            {
                if (runs[net] > 1) cost += 12;
            }
            return cost;
        }

        private List<(int X, int Net)>[]? _rows;

        // On a breadboard: the wires a net's half columns need, as the router prices them (a tree over the columns, longer
        // wires dearer than in proportion, across the gap dearer still), and a wire to the rail beside the half for each
        // column of ground or the supply; never two nets in one column, and a hole has to be left for the wire.
        private double ColumnCost(Dictionary<GridPoint, int> columns)
        {
            var (net, used) = (_columnNets, _columnUse);
            net.Clear();
            used.Clear();
            foreach (var list in _runs) list.Clear();
            Array.Clear(_railHalves);
            _covered.Clear();
            var (cost, alone) = (0.0, -2);
            for (var i = 0; i < _current.Length; ++i)
            {
                if (_current[i] is not { } p) continue;
                for (var k = 0; k < model.Pads[i].Length; ++k)
                {
                    var hole = p.Apply(model.Pads[i][k]);
                    if (!columns.TryGetValue(hole, out var column))
                    {
                        // In its rail (IsValid saw to that).
                        if (model.PadNets[i][k] is >= 0 and var railNet) _railHalves[railNet] |= hole.Y < Breadboard.UpperRow ? 1 : 2;
                        continue;
                    }
                    var n = model.PadNets[i][k] is >= 0 and var known ? known : --alone;
                    used[column] = used.GetValueOrDefault(column) + 1;
                    if (!net.TryAdd(column, n))
                    {
                        if (net[column] != n) cost += 60;
                        continue;
                    }
                    if (n >= 0) _runs[n].Add(new(hole.X, hole.Y >= Breadboard.LowerRow ? LowerMiddle : UpperMiddle));
                }
                foreach (var local in model.Covered[i])
                {
                    var hole = p.Apply(local);
                    _covered.Add(hole);
                    if (columns.TryGetValue(hole, out var column) && !IsPad(i, local)) used[column] = used.GetValueOrDefault(column) + 1;
                }
            }
            for (var n = 0; n < _runs.Length; ++n)
            {
                var runs = _runs[n];
                if (model.RailNets.Contains(n))
                {
                    foreach (var run in runs)
                    {
                        _railHalves[n] |= run.Y == UpperMiddle ? 1 : 2;
                        // The wire to the rail goes straight out of the column: a body in its way means a wire over it or a
                        // sloping one.
                        if (RailWayBlocked(run, IsPlusNet(n))) cost += RailBlockedCost;
                    }
                    // Each column a wire to the rail beside it; the two rails joined once if both halves need them.
                    cost += (runs.Count * (ColumnWireCost + RailWireCost)) + (_railHalves[n] == 3 ? BridgeCost : 0);
                }
                else if (runs.Count > 1)
                {
                    cost += ColumnTree(runs, n);
                }
            }
            foreach (var (column, n) in net)
            {
                if (n >= 0 && _runs[n].Count > 1 && used[column] >= Breadboard.HalfRows) cost += 15;
            }
            return cost;
        }

        // Where the estimate puts a wire's end in each half of a breadboard.
        private const int UpperMiddle = Breadboard.UpperRow + 2, LowerMiddle = Breadboard.LowerRow + 2;
        private const double ColumnWireCost = 7, RailWireCost = 1.5, BridgeCost = 12;

        private readonly int[] _railHalves = new int[model.NetCount];
        private readonly HashSet<GridPoint> _covered = [];
        private const double RailBlockedCost = 6;

        private bool IsPlusNet(int net) => model.PlusNet == net;

        // Whether a lead or a body lies between a half column and its rail: in the column's hole nearest the rail (the wire
        // has to start below it and hop over the part, even over a lead of its own net), in the empty row beside the half,
        // and for the outer rail in the inner one too.
        private bool RailWayBlocked(GridPoint run, bool plus)
        {
            if (run.Y == UpperMiddle)
            {
                return _covered.Contains(new(run.X, Breadboard.UpperRow)) || _covered.Contains(new(run.X, Breadboard.UpperRow - 1))
                    || (plus && _covered.Contains(new(run.X, 1)));
            }
            const int outer = Breadboard.LowerRow + Breadboard.HalfRows - 1;
            return _covered.Contains(new(run.X, outer)) || _covered.Contains(new(run.X, outer + 1)) || (!plus && _covered.Contains(new(run.X, 16)));
        }
        private readonly Dictionary<int, int> _columnNets = [], _columnUse = [];

        private readonly List<GridPoint>[] _runs = [.. Enumerable.Range(0, model.NetCount).Select(_ => new List<GridPoint>())];

        // A minimum spanning tree over a net's half columns, its edges kept for the crossing count.
        private double ColumnTree(List<GridPoint> runs, int net)
        {
            var count = runs.Count;
            Span<double> dist = stackalloc double[count];
            Span<int> from = stackalloc int[count];
            Span<bool> done = stackalloc bool[count];
            dist.Fill(double.PositiveInfinity);
            dist[0] = 0;
            from[0] = -1;
            var total = 0.0;
            for (var step = 0; step < count; ++step)
            {
                var best = -1;
                for (var i = 0; i < count; ++i)
                {
                    if (!done[i] && (best < 0 || dist[i] < dist[best])) best = i;
                }
                done[best] = true;
                total += dist[best];
                if (from[best] >= 0) _edges.Add((runs[from[best]], runs[best], net));
                for (var i = 0; i < count; ++i)
                {
                    if (done[i]) continue;
                    var d = ColumnWire(runs[best], runs[i]);
                    if (d < dist[i])
                    {
                        dist[i] = d;
                        from[i] = best;
                    }
                }
            }
            return total;
        }

        private double ColumnWire(GridPoint a, GridPoint b)
        {
            var length = Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
            // Across the gap, best straight across: columns one above the other, with the holes beside the gap free, or the
            // wire hops over what sits there.
            var across = a.Y == b.Y ? 0 : 4 + (a.X == b.X ? 0 : 5 + Math.Abs(a.X - b.X)) + GapBlocked(a) + GapBlocked(b);
            return ColumnWireCost + (length * 0.5) + (length * length * 0.03) + across;
        }

        private double GapBlocked(GridPoint run) =>
            _covered.Contains(new(run.X, run.Y == UpperMiddle ? Breadboard.UpperRow + Breadboard.HalfRows - 1 : Breadboard.LowerRow))
                ? RailBlockedCost : 0;

        private bool IsPad(int part, GridPoint local) => Array.IndexOf(model.Pads[part], local) >= 0;

        private double Mst(int net)
        {
            var holes = _netHoles[net];
            var n = holes.Count;
            if (n < 2) return 0;
            var dist = n <= 256 ? stackalloc int[n] : new int[n];
            var from = n <= 256 ? stackalloc int[n] : new int[n];
            var done = n <= 256 ? stackalloc bool[n] : new bool[n];
            for (var i = 1; i < n; ++i)
            {
                dist[i] = GridPoint.Manhattan(holes[0], holes[i]);
                from[i] = 0;
            }
            done[0] = true;
            var total = 0;
            for (var added = 1; added < n; ++added)
            {
                var best = -1;
                for (var i = 0; i < n; ++i)
                {
                    if (!done[i] && (best < 0 || dist[i] < dist[best])) best = i;
                }
                done[best] = true;
                total += dist[best];
                if (holes[from[best]] != holes[best]) _edges.Add((holes[from[best]], holes[best], net));
                for (var i = 0; i < n; ++i)
                {
                    if (done[i]) continue;
                    var d = GridPoint.Manhattan(holes[best], holes[i]);
                    if (d < dist[i])
                    {
                        dist[i] = d;
                        from[i] = best;
                    }
                }
            }
            return total;
        }
    }
}
