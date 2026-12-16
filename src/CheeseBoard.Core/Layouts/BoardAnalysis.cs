using System.Collections.Immutable;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Layouts;

/// <summary>A pad of a placed part, in its board hole.</summary>
public sealed record PlacedPad(ComponentId Component, string Designator, Pad Pad, GridPoint Hole);

/// <summary>A placed part with its footprint resolved.</summary>
public sealed record PlacedPart(SchematicComponent Component, Part Part, Footprint Footprint, BoardPlacement Placement, bool Locked)
{
    public Rect2 Body => Placement.Apply(Footprint.Body);

    /// <summary>The space it takes, piece by piece (<see cref="Footprint.Bodies"/>).</summary>
    public IEnumerable<Rect2> Bodies => Footprint.Bodies.Select(Placement.Apply);

    /// <summary>The space other parts keep clear of, piece by piece (<see cref="Footprint.Spaces"/>).</summary>
    public IEnumerable<Rect2> Spaces => Footprint.Spaces.Select(Placement.Apply);

    public IEnumerable<PlacedPad> Pads => Footprint.Pads.Select(p => new PlacedPad(Component.Id, Component.Designator, p, Placement.Apply(p.Offset)));
}

/// <summary>How far a net is: <see cref="Islands"/> separate groups among its placed pins (1 = connected).</summary>
public sealed record NetStatus(string Name, int PinCount, int PlacedPinCount, int Islands, ImmutableArray<string> ShortedWith)
{
    public bool IsRouted => Islands <= 1;

    public bool IsComplete => PlacedPinCount == PinCount && IsRouted && ShortedWith.IsEmpty;
}

/// <summary>An air wire: a connection still to make, between the nearest holes of two groups of a net.</summary>
public readonly record struct RatsnestLine(string Net, GridPoint A, GridPoint B);

/// <summary>
/// What a layout's physical state means: which holes are connected (leads, wires, touching diagonals), each net's
/// status, the air wires still to route, and the DRC problems (DRC001–DRC019). Derived from the snapshot, never stored.
/// </summary>
public sealed class BoardAnalysis
{
    private readonly UnionFind<GridPoint> _connected;
    private readonly Dictionary<GridPoint, HashSet<string>> _rootNets;
    private readonly BoardConductors _conductors;

    /// <summary>A PCB's copper; null on other boards.</summary>
    public PcbCopper? Copper { get; private init; }

    private BoardAnalysis(Layout layout, BoardConductors conductors, UnionFind<GridPoint> connected, Dictionary<GridPoint, HashSet<string>> rootNets, ImmutableArray<PlacedPart> placed,
        ImmutableArray<ComponentId> unplaced, Dictionary<GridPoint, List<PlacedPad>> padsByHole, Dictionary<(ComponentId, string), string> padNets,
        ImmutableArray<NetStatus> nets, ImmutableArray<RatsnestLine> ratsnest, ImmutableArray<Diagnostic> problems)
    {
        Layout = layout;
        _conductors = conductors;
        _connected = connected;
        _rootNets = rootNets;
        Placed = placed;
        Unplaced = unplaced;
        PadsByHole = padsByHole.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<PlacedPad>)kv.Value);
        PadNets = padNets;
        Nets = nets;
        Ratsnest = ratsnest;
        Problems = problems;
    }

    public Layout Layout { get; }

    /// <summary>The placed parts, with their footprints.</summary>
    public ImmutableArray<PlacedPart> Placed { get; }

    /// <summary>Schematic components not on the board yet (the tray), in designator order.</summary>
    public ImmutableArray<ComponentId> Unplaced { get; }

    public IReadOnlyDictionary<GridPoint, IReadOnlyList<PlacedPad>> PadsByHole { get; }

    /// <summary>The net of each placed pad on one, by (component, pad name).</summary>
    public IReadOnlyDictionary<(ComponentId Component, string Pad), string> PadNets { get; }

    public ImmutableArray<NetStatus> Nets { get; }

    public ImmutableArray<RatsnestLine> Ratsnest { get; }

    /// <summary>The DRC problems, worst first.</summary>
    public ImmutableArray<Diagnostic> Problems { get; }

    /// <summary>Everything placed, every net complete, no errors.</summary>
    public bool IsDone => Unplaced.IsEmpty && Nets.All(n => n.IsComplete) && Problems.All(p => p.Severity != Severity.Error);

    public bool AreConnected(GridPoint a, GridPoint b) => Used(a) is { } x && Used(b) is { } y && _connected.Connected(x, y);

    // The hole itself if something is in it, else one that its strip joins it to.
    private GridPoint? Used(GridPoint hole)
    {
        if (_connected.Contains(hole)) return hole;
        foreach (var h in _conductors.At(hole))
        {
            if (_connected.Contains(h)) return h;
        }
        return null;
    }

    /// <summary>The nets present at a hole: none, one, or several (a short).</summary>
    public IReadOnlyCollection<string> NetsAt(GridPoint hole) =>
        Used(hole) is { } used && _rootNets.TryGetValue(_connected.Find(used), out var nets) ? nets : [];

    /// <summary>True if a lead or wire uses the hole.</summary>
    public bool IsUsed(GridPoint hole) => _connected.Contains(hole);

    /// <summary>Every hole connected to this one (itself included, if used), strips with all their holes.</summary>
    public IEnumerable<GridPoint> ConnectedHoles(GridPoint hole)
    {
        if (Used(hole) is not { } used) return _conductors.At(hole);
        var root = _connected.Find(used);
        var holes = _connected.Keys.Where(k => _connected.Find(k) == root);
        return _conductors.Pieces.Count == 0 ? holes : holes.SelectMany(h => _conductors.At(h).Append(h)).Distinct();
    }

    /// <summary>The placed parts of a layout, footprints resolved (unknown footprints are left out).</summary>
    public static IEnumerable<PlacedPart> PlacedParts(Project project, Layout layout)
    {
        foreach (var lp in layout.Parts)
        {
            if (lp.Placement is not { } placement || project.Schematic.Find(lp.Component) is not { } c || project.FindPart(c.PartId) is not { } part) continue;
            if (FootprintOf(project, layout, c) is { } footprint) yield return new(c, part, footprint.At(placement), placement, lp.Locked);
        }
    }

    /// <summary>A component's footprint on a layout: the layout's choice, else the default; null if the id is unknown.</summary>
    public static Footprint? FootprintOf(Project project, Layout layout, SchematicComponent component)
    {
        var id = layout.Find(component.Id)?.Footprint;
        if (id is null && project.FindPart(component.PartId) is { } part) id = Footprints.DefaultFor(part, component, layout.Kind);
        return id is null ? null : Footprints.Find(id);
    }

    public static BoardAnalysis Analyze(Project project, Layout layout) => Analyze(project, layout, SchematicNetlist.Compute(project));

    public static BoardAnalysis Analyze(Project project, Layout layout, Netlist netlist)
    {
        var problems = new List<Diagnostic>();
        var uf = new UnionFind<GridPoint>();
        var bread = layout.Kind == LayoutKind.Breadboard;
        // Soldered together it works, if untidily; a breadboard's or a PCB's hole takes one.
        var sharing = bread || layout.Kind == LayoutKind.Pcb ? Severity.Error : Severity.Warning;
        void Add(Severity severity, string code, string message, IEnumerable<GridPoint> holes, ComponentId? component = null, ElementId? wire = null) =>
            problems.Add(new(severity, code, message, null)
            {
                Holes = [.. holes],
                Components = component is { } c ? [c] : [],
                Elements = wire is { } w ? [w] : [],
            });

        // The parts: unknown footprints first, then pads.
        var placed = new List<PlacedPart>();
        foreach (var lp in layout.Parts)
        {
            if (lp.Placement is null || project.Schematic.Find(lp.Component) is not { } c || project.FindPart(c.PartId) is null) continue;
            if (FootprintOf(project, layout, c) is null)
            {
                Add(Severity.Error, "DRC013", $"{c.Designator}: there is no footprint '{lp.Footprint}'", [], c.Id);
                continue;
            }
        }
        placed.AddRange(PlacedParts(project, layout));
        var padsByHole = new Dictionary<GridPoint, List<PlacedPad>>();
        var padsByName = new Dictionary<(ComponentId, string), List<GridPoint>>();
        foreach (var part in placed)
        {
            var offBoard = new List<GridPoint>();
            foreach (var pad in part.Pads)
            {
                uf.Add(pad.Hole);
                if (!padsByHole.TryGetValue(pad.Hole, out var list)) padsByHole[pad.Hole] = list = [];
                list.Add(pad);
                var key = (part.Component.Id, pad.Pad.Name);
                if (!padsByName.TryGetValue(key, out var holes)) padsByName[key] = holes = [];
                holes.Add(pad.Hole);
                if (!layout.HasHole(pad.Hole)) offBoard.Add(pad.Hole);
            }
            if (offBoard.Count > 0) Add(Severity.Error, "DRC001", bread && offBoard.All(layout.Board.Contains) ? $"{part.Component.Designator} has leads where there are no holes" : $"{part.Component.Designator} is (partly) off the board", offBoard, part.Component.Id);
        }
        // Pads of one part with the same name are connected inside it.
        foreach (var holes in padsByName.Values)
        {
            for (var i = 1; i < holes.Count; ++i) uf.Union(holes[0], holes[i]);
        }
        foreach (var (hole, pads) in padsByHole)
        {
            if (pads.Count < 2) continue;
            Add(Severity.Error, "DRC002", $"Several leads in hole {layout.HoleLabel(hole)}: {string.Join(", ", pads.Select(p => $"{p.Designator} pin {p.Pad.Name}"))}", [hole], pads[0].Component);
        }
        for (var i = 0; i < placed.Count; ++i)
        {
            for (var j = i + 1; j < placed.Count; ++j)
            {
                foreach (var (a, b) in placed[i].Bodies.SelectMany(a => placed[j].Bodies, (a, b) => (a, b)).Where(x => x.a.Overlaps(x.b, 0.05)).Take(1))
                {
                    Add(Severity.Warning, "DRC003", $"{placed[i].Component.Designator} and {placed[j].Component.Designator} overlap", [((a.Center + b.Center) / 2).Round()], placed[i].Component.Id);
                }
                InFront(placed[i], placed[j]);
                InFront(placed[j], placed[i]);
            }
        }

        // A pot's shaft goes out over the board: what stands there is in its way.
        void InFront(PlacedPart part, PlacedPart other)
        {
            if (part.Footprint.Overhang is not { } shaft || !other.Footprint.BlocksShaft) return;
            foreach (var body in other.Bodies.Where(b => b.Overlaps(part.Placement.Apply(shaft), 0.05)).Take(1))
            {
                Add(Severity.Warning, "DRC003", $"{other.Component.Designator} is in the way of {part.Component.Designator}'s shaft", [body.Center.Round()], other.Component.Id);
            }
        }

        void CheckScrew(MountingHole screw, IReadOnlyList<CopperItem>? copperUnder)
        {
            var name = $"the {screw.Name} hole at {layout.HoleLabel(screw.At)}";
            if (screw.Margin(layout.Board) < 1) Add(screw.Margin(layout.Board) < 0 ? Severity.Error : Severity.Warning, "DRC018", $"{char.ToUpperInvariant(name[0])}{name[1..]} is {(screw.Margin(layout.Board) < 0 ? "over" : "very near to")} the edge of the board", [screw.At], wire: screw.Id);
            var drilled = screw.Drilled.ToHashSet();
            foreach (var part in placed)
            {
                if (part.Pads.Any(pad => drilled.Contains(pad.Hole))) Add(Severity.Error, "DRC017", $"{part.Component.Designator} has a lead where {name} is", [screw.At], part.Component.Id, screw.Id);
                else if (part.Spaces.Any(screw.IsUnder)) Add(Severity.Warning, "DRC017", $"{part.Component.Designator} is in the way of the screw in {name}", [screw.At], part.Component.Id, screw.Id);
            }
            foreach (var wire in layout.Wires)
            {
                if (wire is TrackCut || wire == screw || !LayoutEdits.IsInWay(wire, screw)) continue;
                var gone = wire is PcbTrack or Via ? IsInWayOfDrill(wire) : wire is not MountingHole && wire.Holes.Any(drilled.Contains);
                Add(gone ? Severity.Error : Severity.Warning, "DRC017", $"{(wire is MountingHole ? "Another screw" : wire is Jumper ? "A jumper" : wire is PcbTrack or Via ? "Copper" : "A wire")} {(gone ? "runs through" : "is in the way of the screw in")} {name}", [screw.At], wire: wire.Id);
            }

            // Copper has to keep a quarter of a millimetre from the drill.
            bool IsInWayOfDrill(BoardWire wire) => copperUnder?.Any(i => i.Wire == wire.Id && i.DistanceTo((Vec2)screw.At * Units.ToMm(Units.StandardPitch)) < (screw.Drill / 2) + 0.25) == true;
        }

        // The wires.
        var jumperEnds = new Dictionary<GridPoint, int>();
        var diagonals = new Dictionary<(GridPoint Cell, bool Backslash), GridPoint>();
        var conductors = BoardConductors.Of(layout);
        var cuts = new HashSet<GridPoint>();
        if (layout.Kind == LayoutKind.Stripboard)
        {
            foreach (var cut in layout.Wires.OfType<TrackCut>())
            {
                cuts.Add(cut.Hole);
                if (!layout.HasHole(cut.Hole)) Add(Severity.Error, "DRC005", "A track cut is off the board", [cut.Hole], wire: cut.Id);
            }
        }
        foreach (var wire in layout.Wires)
        {
            if (wire is TrackCut or PcbTrack or Via or MountingHole) continue;
            if (wire is Trace bad && !bad.IsWellFormed())
            {
                Add(Severity.Error, "DRC004", "A trace has a segment that is neither straight nor 45°", bad.Path, wire: wire.Id);
                continue;
            }
            var holes = wire.Holes.ToList();
            foreach (var h in holes) uf.Add(h);
            for (var i = 1; i < holes.Count; ++i) uf.Union(holes[0], holes[i]);
            var off = holes.Where(h => !layout.HasHole(h)).ToList();
            if (off.Count > 0) Add(Severity.Error, "DRC005", bread && off.All(layout.Board.Contains) ? "A wire ends where there is no hole" : "A wire leaves the board", off, wire: wire.Id);
            if (wire is Jumper jumper)
            {
                foreach (var end in jumper.Holes)
                {
                    jumperEnds[end] = jumperEnds.GetValueOrDefault(end) + 1;
                    if (padsByHole.TryGetValue(end, out var pads))
                    {
                        Add(sharing, "DRC006", $"A jumper ends in hole {layout.HoleLabel(end)}, which holds {pads[0].Designator}'s lead", [end], pads[0].Component, wire.Id);
                    }
                }
            }
            else if (wire is Trace trace)
            {
                // Two bare wires crossing diagonally between four holes touch.
                foreach (var (a, b) in trace.Segments)
                {
                    var previous = a;
                    foreach (var p in GridPoint.Line(a, b).Skip(1))
                    {
                        var d = p - previous;
                        if (d.X != 0 && d.Y != 0)
                        {
                            var cell = new GridPoint(Math.Min(p.X, previous.X), Math.Min(p.Y, previous.Y));
                            var backslash = d.X * d.Y > 0;
                            diagonals.TryAdd((cell, backslash), previous);
                            if (diagonals.TryGetValue((cell, !backslash), out var other)) uf.Union(previous, other);
                        }
                        previous = p;
                    }
                }
            }
        }
        foreach (var (hole, count) in jumperEnds)
        {
            if (count > 1) Add(sharing, "DRC007", $"{count} jumper ends share hole {layout.HoleLabel(hole)}", [hole]);
        }

        // The strips join what is in their holes; in a cut there is no copper to solder to.
        foreach (var piece in conductors.Pieces)
        {
            GridPoint? first = null;
            foreach (var hole in piece)
            {
                if (!uf.Contains(hole)) continue;
                if (first is { } f) uf.Union(f, hole);
                else first = hole;
            }
        }
        foreach (var hole in cuts)
        {
            if (!uf.Contains(hole)) continue;
            var lead = padsByHole.TryGetValue(hole, out var pads) ? pads[0] : null;
            Add(Severity.Error, "DRC014", $"The strip is cut at {layout.HoleLabel(hole)}, where {(lead is null ? "a wire" : $"{lead.Designator}'s lead")} is: nothing holds it there", [hole], lead?.Component);
        }

        // The schematic's nets on the pads.
        var placedById = placed.ToDictionary(p => p.Component.Id);
        var padNets = new Dictionary<(ComponentId, string), string>();
        foreach (var net in netlist.Nets)
        {
            foreach (var pin in net.Pins)
            {
                if (!placedById.TryGetValue(pin.Component, out var part)) continue;
                var pads = PadsOf(part, pin.Pin);
                if (pads.Count == 0)
                {
                    Add(Severity.Error, "DRC008", $"{part.Component.Designator}'s footprint has no pad for pin {pin.Pin} (net {net.Name})", [], part.Component.Id);
                }
                foreach (var pad in pads) padNets.TryAdd((part.Component.Id, pad.Name), net.Name);
            }
        }
        PcbCopper? copper = null;
        if (layout.Kind == LayoutKind.Pcb)
        {
            copper = PcbCopper.Build(layout, placed, pad => padNets.GetValueOrDefault((pad.Component, pad.Pad.Name)));
            foreach (var group in copper.Groups)
            {
                GridPoint? first = null;
                foreach (var pad in group.Select(i => copper.Items[i].Pad).OfType<PlacedPad>())
                {
                    if (first is { } f) uf.Union(f, pad.Hole);
                    else first = pad.Hole;
                }
            }
            foreach (var problem in PcbChecks.Run(copper)) problems.Add(problem);
        }
        foreach (var screw in layout.Wires.OfType<MountingHole>()) CheckScrew(screw, copper?.Items);
        var rootNets = new Dictionary<GridPoint, HashSet<string>>();
        var rootFloating = new Dictionary<GridPoint, List<PlacedPad>>();
        foreach (var (hole, pads) in padsByHole)
        {
            var root = uf.Find(hole);
            foreach (var pad in pads)
            {
                if (padNets.TryGetValue((pad.Component, pad.Pad.Name), out var netName))
                {
                    if (!rootNets.TryGetValue(root, out var set)) rootNets[root] = set = [];
                    set.Add(netName);
                }
                else
                {
                    if (!rootFloating.TryGetValue(root, out var list)) rootFloating[root] = list = [];
                    list.Add(pad);
                }
            }
        }
        foreach (var (root, nets) in rootNets)
        {
            if (nets.Count < 2) continue;
            var names = nets.Order(StringComparer.Ordinal).ToList();
            var holes = padsByHole.Keys.Where(h => uf.Find(h) == root).Take(16);
            Add(Severity.Error, "DRC009", $"Short circuit between {string.Join(", ", names)}", holes);
        }
        foreach (var (root, pads) in rootFloating)
        {
            if (!rootNets.TryGetValue(root, out var nets)) continue;
            foreach (var pad in pads)
            {
                Add(Severity.Warning, "DRC010", $"{pad.Designator} pin {pad.Pad.Name} is on no net but is wired to {string.Join(", ", nets)}", [pad.Hole], pad.Component);
            }
        }

        // Each net's status, and the air wires.
        var holesByRoot = uf.Keys.GroupBy(uf.Find).ToDictionary(g => g.Key, g => g.ToList());
        var statuses = ImmutableArray.CreateBuilder<NetStatus>();
        var ratsnest = ImmutableArray.CreateBuilder<RatsnestLine>();
        foreach (var net in netlist.Nets)
        {
            var placedPins = 0;
            var roots = new List<GridPoint>();
            foreach (var pin in net.Pins)
            {
                if (!placedById.TryGetValue(pin.Component, out var part) || PadsOf(part, pin.Pin) is not { Count: > 0 } pads) continue;
                ++placedPins;
                var root = uf.Find(part.Placement.Apply(pads[0].Offset));
                if (!roots.Contains(root)) roots.Add(root);
            }
            var shorted = roots.SelectMany(r => rootNets.TryGetValue(r, out var s) ? s : []).Where(n => n != net.Name).Distinct().Order(StringComparer.Ordinal).ToImmutableArray();
            statuses.Add(new(net.Name, net.Pins.Length, placedPins, roots.Count, shorted));
            if (roots.Count > 1)
            {
                var lines = SpanningLines(net.Name, [.. roots.Select(r => conductors.Pieces.Count == 0 ? holesByRoot[r] : holesByRoot[r].SelectMany(h => conductors.At(h).Append(h)).Distinct().ToList())]).ToList();
                ratsnest.AddRange(lines);
                Add(Severity.Error, "DRC011", $"Net {net.Name} is not connected yet ({roots.Count} separate pieces)", lines.SelectMany(l => new[] { l.A, l.B }).Distinct());
            }
        }
        var unplaced = project.Schematic.Components.Where(c => !placedById.ContainsKey(c.Id) && project.FindPart(c.PartId) is not null)
            .OrderBy(c => c.Designator, DesignatorComparer.Instance).ToList();
        if (unplaced.Count > 0)
        {
            Add(Severity.Info, "DRC012", $"{unplaced.Count} part(s) not on the board yet: {string.Join(", ", unplaced.Take(12).Select(c => c.Designator))}{(unplaced.Count > 12 ? ", …" : "")}", []);
        }
        if (layout.Kind == LayoutKind.Stripboard)
        {
            foreach (var screw in layout.Wires.OfType<MountingHole>())
            {
                var under = screw.Holes.Except(screw.Drilled).Where(layout.Board.Contains)
                    .SelectMany(h => conductors.At(h).Where(uf.Contains).Take(1)).SelectMany(h => rootNets.TryGetValue(uf.Find(h), out var names) ? names : []).Distinct().Order(StringComparer.Ordinal).ToList();
                if (under.Count > 1) Add(Severity.Info, "DRC019", $"The strips round the {screw.Name} hole at {layout.HoleLabel(screw.At)} carry {string.Join(", ", under)}: use a plastic washer or standoff, metal would join them", [screw.At], wire: screw.Id);
            }
        }
        return new(layout, conductors, uf, rootNets, [.. placed], [.. unplaced.Select(c => c.Id)], padsByHole, padNets, statuses.ToImmutable(), ratsnest.ToImmutable(),
            [.. problems.OrderByDescending(p => p.Severity)])
        { Copper = copper };
    }

    /// <summary>The pads a schematic pin (by number) goes to on a placed part; the symbol's pin name is the fallback.</summary>
    public static IReadOnlyList<Pad> PadsOf(PlacedPart part, string pinNumber) =>
        part.Footprint.PadsFor(pinNumber, part.Part.Symbol.Pins.FirstOrDefault(p => p.Number == pinNumber)?.Name);

    // Joins groups of holes by a minimum spanning tree (Prim), between the closest holes of each pair of groups.
    private static IEnumerable<RatsnestLine> SpanningLines(string net, List<List<GridPoint>> groups)
    {
        var inTree = new bool[groups.Count];
        inTree[0] = true;
        var best = new int[groups.Count];
        var pair = new (GridPoint A, GridPoint B)[groups.Count];
        for (var i = 1; i < groups.Count; ++i) (best[i], pair[i]) = Closest(groups[0], groups[i]);
        for (var added = 1; added < groups.Count; ++added)
        {
            var next = -1;
            for (var i = 0; i < groups.Count; ++i)
            {
                if (!inTree[i] && (next < 0 || best[i] < best[next])) next = i;
            }
            inTree[next] = true;
            yield return new(net, pair[next].A, pair[next].B);
            for (var i = 0; i < groups.Count; ++i)
            {
                if (inTree[i]) continue;
                var (d, p) = Closest(groups[next], groups[i]);
                if (d < best[i]) (best[i], pair[i]) = (d, p);
            }
        }

        static (int, (GridPoint, GridPoint)) Closest(List<GridPoint> a, List<GridPoint> b)
        {
            var best = int.MaxValue;
            var pair = (a[0], b[0]);
            foreach (var p in a)
            {
                foreach (var q in b)
                {
                    var d = GridPoint.DistanceSquared(p, q);
                    if (d < best) (best, pair) = (d, (p, q));
                }
            }
            return (best, pair);
        }
    }
}
