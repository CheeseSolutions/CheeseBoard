using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Editing;

/// <summary>A component to draw.</summary>
public sealed record DraftComponent(ComponentId Id, Part Part, string Designator, string Value)
{
    public ImmutableSortedDictionary<string, string> Properties { get; init; } = ImmutableSortedDictionary<string, string>.Empty;
}

/// <summary>A net to draw.</summary>
/// <param name="Name">Its name, or null for one that needs none (it gets N1, N2, … where it has to be named).</param>
public sealed record DraftNet(string? Name, ImmutableArray<PinRef> Pins);

/// <summary>
/// Draws a schematic for a netlist (grown out of PerfCad's drafter). Each IC, transistor or tube gets the two-pin parts
/// at its pins hung onto them with wires, and chains of them; what is left over, and every connection further away, is
/// made with net labels and power ports. The clusters stand in rows. The drawing has exactly the netlist it was given.
/// </summary>
public static class SchematicDrafter
{
    private const long G = Units.SchematicGrid;

    // The room a character of a label takes, in grid steps.
    private const double CharWidth = 0.84;

    private const int LongestChain = 4;

    private sealed class Cluster
    {
        public List<SchematicComponent> Components { get; } = [];

        public List<Wire> Wires { get; } = [];

        public List<NetLabel> Labels { get; } = [];

        public List<PowerPort> Ports { get; } = [];

        public List<Rect> Taken { get; } = [];

        public int Rank { get; init; }

        public Rect Bounds => Taken.Aggregate((a, b) => a.Union(b));

        public bool IsFree(Rect box) => !Taken.Any(box.Overlaps);
    }

    private readonly record struct Outward(Point Step)
    {
        public bool IsUp => Step.Y < 0;

        public bool IsDown => Step.Y > 0;
    }

    /// <summary>Draws the components and nets.</summary>
    public static Schematic Draft(IReadOnlyList<DraftComponent> components, IReadOnlyList<DraftNet> nets) => new Drafting(components, nets).Run();

    /// <summary>Draws a project's schematic anew: the same components and nets, in order. A net keeps its name; its other names (aliases) go.</summary>
    public static Edit Redraw() => new("Redraw the schematic", project =>
    {
        var s = project.Schematic;
        var drawn = s.Components.Where(c => project.FindPart(c.PartId) is not null).ToList();
        if (drawn.Count == 0) return project;
        var netlist = SchematicNetlist.Compute(project);
        var schematic = Draft(
            [.. drawn.Select(c => new DraftComponent(c.Id, project.FindPart(c.PartId)!, c.Designator, c.Value) { Properties = c.Properties })],
            [.. netlist.Nets.Where(n => n.Pins.Length > 1 || n.IsNamed).Select(n => new DraftNet(n.IsNamed ? n.Name : null, n.Pins))]);
        return project with { Schematic = schematic with { Components = [.. schematic.Components, .. s.Components.Except(drawn)] } };
    });

    /// <summary>Whether a net is a ground or a supply by its name (GND, +9V, VCC, B+), and so drawn as a port.</summary>
    public static PowerStyle? PowerStyleOf(string? name)
    {
        if (name is null) return null;
        var n = name.TrimStart('/').ToUpperInvariant();
        if (n is "GND" or "0" or "AGND" or "DGND" or "PGND" or "GNDA" or "GNDD" or "EARTH" or "CHASSIS") return PowerStyle.Ground;
        if (n is "VCC" or "VDD" or "VEE" or "VSS" or "V+" or "V-" or "B+" or "VAA" or "HT") return PowerStyle.Rail;
        return n.Length > 2 && n[0] is '+' or '-' && char.IsAsciiDigit(n[1]) && n.Contains('V', StringComparison.Ordinal) ? PowerStyle.Rail : null;
    }

    private sealed class Drafting
    {
        private readonly IReadOnlyList<DraftComponent> _components;
        private readonly Dictionary<ComponentId, DraftComponent> _byId;
        private readonly Dictionary<PinRef, int> _netOf = [];
        private readonly IReadOnlyList<DraftNet> _nets;
        private readonly string[] _names;
        private readonly HashSet<ComponentId> _placed = [];

        public Drafting(IReadOnlyList<DraftComponent> components, IReadOnlyList<DraftNet> nets)
        {
            (_components, _nets) = (components, nets);
            _byId = components.ToDictionary(c => c.Id);
            var taken = nets.Select(n => n.Name).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            _names = new string[nets.Count];
            var next = 1;
            for (var i = 0; i < nets.Count; ++i)
            {
                foreach (var pin in nets[i].Pins) _netOf.TryAdd(pin, i);
                var name = nets[i].Name;
                while (name is null)
                {
                    if (taken.Add($"N{next}")) name = $"N{next}";
                    ++next;
                }
                _names[i] = name;
            }
        }

        public Schematic Run()
        {
            var clusters = new List<Cluster>();
            foreach (var c in _components.OrderBy(Rank).ThenBy(c => c.Designator, DesignatorComparer.Instance))
            {
                if (_placed.Contains(c.Id)) continue;
                var cluster = new Cluster { Rank = Rank(c) };
                var pins = Place(cluster, c, new Transform(Point.Zero));
                Grow(cluster, pins);
                clusters.Add(cluster);
            }
            return Pack(clusters);
        }

        private static int Rank(DraftComponent c)
        {
            var pins = c.Part.Symbol.Pins.Length;
            if (c.Part.ReferencePrefix is "J" or "P" or "CN" or "BT" or "V" && pins <= 2) return 4;
            return pins switch { > 3 => 0, 3 => 1, _ => 3 };
        }

        // The component's body and pins are taken; returns its connected pins with the way out of each.
        private List<(Point At, Outward Out, int Net)> Place(Cluster cluster, DraftComponent c, Transform placement)
        {
            _placed.Add(c.Id);
            cluster.Components.Add(new(c.Id, c.Part.Id, c.Designator, c.Value, placement) { Properties = c.Properties });
            cluster.Taken.Add(Space(c, placement));
            var pins = new List<(Point, Outward, int)>();
            foreach (var pin in c.Part.Symbol.Pins)
            {
                if (!_netOf.TryGetValue(new(c.Id, pin.Number), out var net)) continue;
                pins.Add((placement.Apply(pin.Position), OutOf(c.Part.Symbol, pin, placement), net));
            }
            return pins;
        }

        private static Outward OutOf(Symbol symbol, SymbolPin pin, Transform placement)
        {
            var d = pin.Position - pin.Inner;
            // A pin without a line: away from the nearest side of the body.
            if (d == Point.Zero)
            {
                var (b, p) = (symbol.Body, pin.Position);
                (long Distance, Point Step)[] sides = [(p.X - b.Min.X, new(-1, 0)), (b.Max.X - p.X, new(1, 0)), (p.Y - b.Min.Y, new(0, -1)), (b.Max.Y - p.Y, new(0, 1))];
                d = sides.MinBy(s => s.Distance).Step;
            }
            var step = Math.Abs(d.X) >= Math.Abs(d.Y) ? new Point(Math.Sign(d.X), 0) : new Point(0, Math.Sign(d.Y));
            return new(placement.Apply(step) - placement.Apply(Point.Zero));
        }

        // Its body, its pins short of their ends, and its designator and value.
        private static Rect Space(DraftComponent c, Transform placement)
        {
            var body = placement.Apply(c.Part.Symbol.Body);
            var all = c.Part.Symbol.Pins.Aggregate(body, (r, p) => r.Include(placement.Apply(p.Position)));
            var text = (long)(Math.Max(c.Designator.Length, c.Value.Length) * CharWidth * G) + G;
            var upright = all.Height > body.Height;
            return upright
                ? all.Inflate(G / 2).Union(new(new(body.Max.X, body.Center.Y - (3 * G / 2)), new(body.Max.X + text, body.Center.Y + (3 * G / 2))))
                : all.Inflate(G / 2).Union(new(new(body.Center.X - (text / 2), body.Min.Y - (2 * G)), new(body.Center.X + (text / 2), body.Max.Y + (2 * G))));
        }

        private void Grow(Cluster cluster, List<(Point At, Outward Out, int Net)> pins)
        {
            // Each pin's way out is kept clear for its label, until it is drawn.
            var waiting = pins.Select(p => (p.At, p.Out, p.Net, Kept: FreeEnding(cluster, p.At, p.Out, p.Net).Space)).ToList();
            foreach (var w in waiting) cluster.Taken.Add(w.Kept);
            foreach (var (at, way, net, kept) in waiting)
            {
                cluster.Taken.Remove(kept);
                End(cluster, at, way, net, 0);
            }
        }

        // Draws what is at the end of a pin: the parts hung onto it if any fit, else its label or port.
        private void End(Cluster cluster, Point at, Outward way, int net, int depth)
        {
            // A supply or ground has its symbol; a chain through it would tell nothing.
            if (depth < LongestChain && PowerStyleOf(_nets[net].Name) is null && Hang(cluster, at, way, net, depth)) return;
            var ending = FreeEnding(cluster, at, way, net);
            cluster.Taken.Add(ending.Space);
            Draw(cluster, at, way, net, ending.End, ending.Port);
        }

        private void Draw(Cluster cluster, Point at, Outward way, int net, Point end, PowerStyle? style)
        {
            cluster.Wires.Add(new(ElementId.New(), at, end));
            if (style is { } port) cluster.Ports.Add(new(ElementId.New(), _names[net], end, port));
            else cluster.Labels.Add(new(ElementId.New(), _names[net], end, Reading(way)));
        }

        // A two-pin part that may be hung onto a net, and one hung: where, which way, and what its other end needs.
        private readonly record struct Candidate(DraftComponent Component, SymbolPin Near, SymbolPin Far, int Beyond);

        private readonly record struct Hung(Candidate Part, Outward Way, Transform Placement, Point Start, Rect[] Spaces, Rect Ending);

        private List<Candidate> Candidates(int net)
        {
            var found = new List<Candidate>();
            foreach (var pin in _nets[net].Pins)
            {
                if (_placed.Contains(pin.Component) || !_byId.TryGetValue(pin.Component, out var c) || c.Part.Symbol.Pins is not [var a, var b]) continue;
                var (near, far) = a.Number == pin.Pin ? (a, b) : (b, a);
                var along = far.Position - near.Position;
                if ((along.X != 0 && along.Y != 0) || along == Point.Zero) continue;
                if (_netOf.TryGetValue(new(c.Id, far.Number), out var beyond) && beyond != net) found.Add(new(c, near, far, beyond));
            }
            return found;
        }

        // How odd a part looks going a way: supplies are up, ground is down, signals go sideways.
        private int Oddness(Candidate c, Outward way) => PowerStyleOf(_nets[c.Beyond].Name) switch
        {
            PowerStyle.Ground => way.IsDown ? 0 : way.IsUp ? 3 : 2,
            PowerStyle.Rail => way.IsUp ? 0 : way.IsDown ? 3 : 2,
            _ => way.Step.X != 0 ? 0 : 1,
        };

        // Hangs up to three parts onto a pin: the wire goes out to a knot, and they go on from there, ahead and to both
        // sides. The nearest knot with room for the most of them is taken.
        private bool Hang(Cluster cluster, Point at, Outward way, int net, int depth)
        {
            var candidates = Candidates(net);
            if (candidates.Count == 0) return false;
            var side = new Point(way.Step.Y, way.Step.X);
            Outward[] ways = [way, new(side), new(Point.Zero - side)];

            (Point Knot, List<Hung> Parts, Outward? Label)? best = null;
            foreach (var distance in (int[])[2, 4, 6, 8, 10, 12, 14])
            {
                var knot = at + (way.Step * (distance * G));
                var stem = Around(at + (way.Step * G), knot, G / 2);
                if (!cluster.IsFree(stem)) break;
                var parts = new List<Hung>();
                foreach (var c in candidates.OrderBy(c => ways.Min(w => Oddness(c, w))))
                {
                    foreach (var w in ways.Where(w => Oddness(c, w) < 3 && parts.All(p => p.Way != w)).OrderBy(w => Oddness(c, w)))
                    {
                        if (Fit(cluster, stem, parts, c, knot, w) is not { } hung) continue;
                        parts.Add(hung);
                        break;
                    }
                }
                if (parts.Count == 0 || parts.Count <= (best?.Parts.Count ?? 0)) continue;

                // The net goes on elsewhere: it needs its name, on a way left free.
                Outward? label = null;
                if (_nets[net].Name is not null || _nets[net].Pins.Any(p => !OnTheSpot(cluster, p, at) && !parts.Any(h => h.Part.Component.Id == p.Component && h.Part.Near.Number == p.Pin)))
                {
                    foreach (var w in ways.Where(w => parts.All(p => p.Way != w)))
                    {
                        if (!IsFree(cluster, parts, Ending(knot, w, net).Space)) continue;
                        label = w;
                        break;
                    }
                    if (label is null && parts.Count == ways.Length)
                    {
                        // Every way has a part: the last one makes room.
                        label = parts[^1].Way;
                        parts.RemoveAt(parts.Count - 1);
                        if (!IsFree(cluster, parts, Ending(knot, label.Value, net).Space) || parts.Count <= (best?.Parts.Count ?? 0)) continue;
                    }
                    if (label is null) continue;
                }
                best = (knot, parts, label);
                if (parts.Count == Math.Min(candidates.Count, ways.Length)) break;
            }
            if (best is not var (to, chosen, name)) return false;

            cluster.Wires.Add(new(ElementId.New(), at, to));
            cluster.Taken.Add(Around(at + (way.Step * G), to, G / 2));
            if (name is { } free)
            {
                var ending = Ending(to, free, net);
                cluster.Taken.Add(ending.Space);
                Draw(cluster, to, free, net, ending.End, ending.Port);
            }
            foreach (var hung in chosen)
            {
                cluster.Wires.Add(new(ElementId.New(), to, hung.Start));
                cluster.Taken.AddRange(hung.Spaces);
                cluster.Taken.Add(hung.Ending);
                Place(cluster, hung.Part.Component, hung.Placement);
            }
            foreach (var hung in chosen)
            {
                cluster.Taken.Remove(hung.Ending);
                End(cluster, hung.Placement.Apply(hung.Part.Far.Position), hung.Way, hung.Part.Beyond, depth + 1);
            }
            return true;
        }

        private Hung? Fit(Cluster cluster, Rect stem, List<Hung> others, Candidate c, Point knot, Outward way)
        {
            var along = c.Far.Position - c.Near.Position;
            var rotation = Enum.GetValues<Rotation>().First(r => r.Apply(along) is var d && new Point(Math.Sign(d.X), Math.Sign(d.Y)) == way.Step);
            foreach (var gap in (int[])[2, 4, 8])
            {
                var start = knot + (way.Step * (gap * G));
                var placement = new Transform(start - rotation.Apply(c.Near.Position), rotation);
                Rect[] spaces = [Space(c.Component, placement), Around(knot + (way.Step * G), start - (way.Step * G), G / 2)];
                var ending = Ending(placement.Apply(c.Far.Position), way, c.Beyond).Space;
                if (spaces.Append(ending).All(r => !r.Overlaps(stem) && IsFree(cluster, others, r))) return new(c, way, placement, start, spaces, ending);
            }
            return null;
        }

        private static bool IsFree(Cluster cluster, List<Hung> parts, Rect space) =>
            cluster.IsFree(space) && !parts.Any(p => p.Ending.Overlaps(space) || p.Spaces.Any(space.Overlaps));

        // Whether a pin of the cluster is right at a point.
        private bool OnTheSpot(Cluster cluster, PinRef pin, Point at) =>
            cluster.Components.FirstOrDefault(c => c.Id == pin.Component) is { } c && _byId[c.Id].Part.Symbol.FindPin(pin.Pin) is { } p && c.Placement.Apply(p.Position) == at;

        // An ending with a wire long enough to bring its name or symbol clear of the part's own text (a pot's wiper).
        private (Rect Space, Point End, PowerStyle? Port) FreeEnding(Cluster cluster, Point at, Outward way, int net)
        {
            foreach (var length in (int[])[2, 4, 6, 8, 10])
            {
                var ending = Ending(at, way, net, length);
                if (cluster.IsFree(ending.Tip)) return (ending.Space, ending.End, ending.Port);
            }
            var shortest = Ending(at, way, net);
            return (shortest.Space, shortest.End, shortest.Port);
        }

        private (Rect Space, Point End, PowerStyle? Port, Rect Tip) Ending(Point at, Outward way, int net, int length = 2)
        {
            var style = PowerStyleOf(_nets[net].Name);
            // A ground symbol hangs down and a rail stands up: the other way round they would sit on the pin.
            if ((style == PowerStyle.Ground && way.IsUp) || (style == PowerStyle.Rail && way.IsDown)) style = null;
            var end = at + (way.Step * (length * G));
            var run = Around(at + (way.Step * G), end, G / 2);
            if (style is not { } port)
            {
                var text = TextSpace(end, way, _names[net]);
                return (run.Union(text), end, null, text);
            }
            var half = (long)(Math.Max(2, _names[net].Length * CharWidth) * G / 2) + (G / 2);
            var symbol = port == PowerStyle.Ground ? new Rect(new(end.X - half, end.Y), new(end.X + half, end.Y + (3 * G))) : new Rect(new(end.X - half, end.Y - (3 * G)), new(end.X + half, end.Y));
            return (run.Union(symbol), end, port, symbol);
        }

        private static Rect Around(Point a, Point b, long margin) => Rect.FromCorners(a, b).Inflate(margin);

        private static Rect TextSpace(Point at, Outward way, string text)
        {
            var length = (long)(((text.Length * CharWidth) + 1.2) * G);
            // The text is always level: beside the end, or centred above or below it.
            return way.Step.X != 0
                ? Rect.FromCorners(at - new Point(0, G * 4 / 5), at + (way.Step * length) + new Point(0, G * 4 / 5))
                : Rect.FromCorners(at - new Point(length / 2, 0), at + (way.Step * (2 * G)) + new Point(length / 2, 0));
        }

        private static Rotation Reading(Outward way) => way.Step switch
        {
            { X: < 0 } => Rotation.R180,
            { Y: < 0 } => Rotation.R270,
            { Y: > 0 } => Rotation.R90,
            _ => Rotation.R0,
        };

        // Rows of clusters, the ones with the big parts first, about as wide as a screen.
        private Schematic Pack(List<Cluster> clusters)
        {
            const long gap = 3 * G;
            var area = clusters.Sum(c => (double)(c.Bounds.Width + gap) * (c.Bounds.Height + gap));
            var width = Math.Max(60 * G, (long)(Math.Sqrt(area) * 1.5));
            var schematic = Schematic.Empty;
            var (x, y, height) = (0L, 0L, 0L);
            var components = new List<SchematicComponent>();
            foreach (var cluster in clusters.OrderBy(c => c.Rank == 4 ? 1 : 0))
            {
                var bounds = cluster.Bounds;
                if (x > 0 && x + bounds.Width > width) (x, y, height) = (0, y + height + gap, 0);
                var by = new Point(Up(x - bounds.Min.X), Up(y - bounds.Min.Y));
                components.AddRange(cluster.Components.Select(c => c with { Placement = c.Placement with { Offset = c.Placement.Offset + by } }));
                schematic = schematic with
                {
                    Wires = schematic.Wires.AddRange(cluster.Wires.Select(w => w with { A = w.A + by, B = w.B + by })),
                    Labels = schematic.Labels.AddRange(cluster.Labels.Select(l => l with { Position = l.Position + by })),
                    Ports = schematic.Ports.AddRange(cluster.Ports.Select(p => p with { Position = p.Position + by })),
                };
                x = by.X + bounds.Max.X + gap;
                height = Math.Max(height, by.Y + bounds.Max.Y - y);
            }
            // In the order given: it is the parts list's.
            var order = _components.Select((c, i) => (c.Id, i)).ToDictionary(p => p.Id, p => p.i);
            return schematic with { Components = [.. components.OrderBy(c => order[c.Id])] };
        }

        private static long Up(long v) => (long)Math.Ceiling((double)v / (2 * G)) * 2 * G;
    }
}
